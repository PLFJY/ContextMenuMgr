using System.Runtime.InteropServices;
using Windows.Win32;
using Windows.Win32.Foundation;
using Windows.Win32.UI.Accessibility;

namespace ContextMenuMgr.TrayHost;

internal sealed partial class FluentTrayMenu
{
    private MenuAccessible? _accessible;
    private bool _accessibilityOpened;

    private nint GetAccessibilityObject(nint wParam)
    {
        _accessible ??= new MenuAccessible(this);
        return PInvoke.LresultFromObject(typeof(IAccessible).GUID,
            new WPARAM(unchecked((nuint)wParam)), _accessible).Value;
    }

    private void NotifyAccessibilityOpened()
    {
        if (_closed) return;
        _accessibilityOpened = true;
        PInvoke.NotifyWinEvent(0x6, new HWND(_window), -4, 0); // EVENT_SYSTEM_MENUPOPUPSTART
        NotifyAccessibilityFocus();
    }

    private void NotifyAccessibilityFocus()
    {
        if (_accessibilityOpened && !_closed)
            PInvoke.NotifyWinEvent(0x8005, new HWND(_window), -4, _selected + 1); // EVENT_OBJECT_FOCUS
    }

    private void NotifyAccessibilityClosed()
    {
        if (!_accessibilityOpened) return;
        _accessibilityOpened = false;
        // WM_NCDESTROY can arrive after USER32 has already detached the HWND.
        if (_window != 0)
            PInvoke.NotifyWinEvent(0x7, new HWND(_window), -4, 0); // EVENT_SYSTEM_MENUPOPUPEND
        _accessible = null; // Clients may retain the CCW; its methods reject the closed menu.
    }

    // Simple MSAA children have consecutive IDs 1..Count. No IEnumVARIANT or second UI tree is needed.
    // The Windows MSAA-to-UIA proxy exposes these same items to UI Automation/Narrator.
    [ComVisible(true), ClassInterface(ClassInterfaceType.None)]
    private sealed class MenuAccessible(FluentTrayMenu menu) : IAccessible
    {
        private const int NotImplemented = unchecked((int)0x80004001);

        private int Child(object value)
        {
            if (menu._closed) throw new COMException("Menu closed.", unchecked((int)0x800401FD));
            if (value is not int id || id < 0 || id > menu._items.Count)
                throw new ArgumentException("Invalid child ID.");
            return id;
        }

        private static unsafe BSTR Text(string text) => new(Marshal.StringToBSTR(text));
        private static COMException Unsupported() => new("Unsupported accessibility operation.", NotImplemented);

        public unsafe object accParent
        {
            get
            {
                Child(0);
                Guid iid = typeof(IAccessible).GUID;
                PInvoke.CreateStdAccessibleObject(new HWND(menu._window), 0, &iid, out object parent).ThrowOnFailure();
                return parent;
            }
        }
        public int accChildCount { get { Child(0); return menu._items.Count; } }
        public object get_accChild(object child) => Child(child) == 0 ? this : null!;
        public BSTR get_accName(object child) => Text(Child(child) is 0 ? "Context Menu Manager Plus" : menu._items[(int)child - 1].Label);
        public BSTR get_accValue(object child) { Child(child); return default; }
        public BSTR get_accDescription(object child) { Child(child); return default; }
        public object get_accRole(object child) => Child(child) == 0 ? 0xB : 0xC; // MENUPOPUP / MENUITEM
        public object get_accState(object child)
        {
            int id = Child(child);
            int state = 0x100000; // STATE_SYSTEM_FOCUSABLE
            if (id == menu._selected + 1) state |= 0x4; // FOCUSED
            if (id > 0)
            {
                var item = menu._items[id - 1];
                if (!item.Enabled) state = 0x1; // UNAVAILABLE
                if (item.Checked == true) state |= 0x10; // CHECKED
            }
            return state;
        }
        public BSTR get_accHelp(object child) { Child(child); return default; }
        public unsafe int get_accHelpTopic(BSTR* file, object child)
        {
            Child(child);
            if (file != null) *file = default;
            return -1;
        }
        public BSTR get_accKeyboardShortcut(object child) { Child(child); return default; }
        public object accFocus { get { Child(0); return menu._selected + 1; } }
        public object accSelection { get { Child(0); return menu._selected < 0 ? null! : menu._selected + 1; } }
        public BSTR get_accDefaultAction(object child)
        {
            int id = Child(child);
            return id > 0 && menu._items[id - 1].Enabled ? Text(menu._accessibleAction) : default;
        }
        public void accSelect(int flags, object child)
        {
            int id = Child(child);
            if ((flags & ~0x3) != 0 || flags == 0 || id == 0 || !menu._items[id - 1].Enabled)
                throw new ArgumentException("Invalid menu selection.");
            // A managed CCW can be called from a UIA/MSAA worker apartment. Graphics RCWs must
            // stay on the tray thread; SendMessage completes selection there before returning.
            nint result = SendMessage(menu._window, AccessibilitySelectMessage, flags, id);
            Child(0); // The menu can be canceled while a cross-thread send is being dispatched.
            Marshal.ThrowExceptionForHR(unchecked((int)result));
        }
        public void accLocation(out int left, out int top, out int width, out int height, object child)
        {
            int id = Child(child);
            var frame = menu.CurrentFrame;
            left = menu._left;
            top = menu._top + frame.TopOffset;
            width = menu._layout.Width;
            height = frame.Height;
            if (id == 0) return;
            int itemTop = menu._layout.ItemTops[id - 1] + frame.ContentOffset;
            int bottom = Math.Min(frame.Height, itemTop + menu._layout.ItemHeight);
            top += Math.Max(0, itemTop);
            height = Math.Max(0, bottom - Math.Max(0, itemTop));
            left += menu._layout.Padding;
            width -= 2 * menu._layout.Padding;
        }
        public object accNavigate(int direction, object start)
        {
            int id = Child(start);
            int next = direction switch
            {
                7 when id == 0 => 1, // FIRSTCHILD
                8 when id == 0 => menu._items.Count, // LASTCHILD
                2 or 5 when id > 0 => id + 1, // DOWN / NEXT
                1 or 6 when id > 0 => id - 1, // UP / PREVIOUS
                _ => -1
            };
            return next > 0 && next <= menu._items.Count ? next : null!;
        }
        public object accHitTest(int x, int y)
        {
            Child(0);
            var frame = menu.CurrentFrame;
            x -= menu._left;
            y -= menu._top + frame.TopOffset;
            if (x < 0 || y < 0 || x >= menu._layout.Width || y >= frame.Height) return null!;
            return frame.HitTest(menu._layout, x, y) + 1;
        }
        public void accDoDefaultAction(object child)
        {
            int id = Child(child);
            if (id == 0 || !menu._items[id - 1].Enabled) throw new ArgumentException("Menu item unavailable.");
            // Post input back to the existing tray loop; don't destroy a COM server during its call.
            PostMessage(menu._window, AccessibilityInvokeMessage, id, 0);
        }
        public void put_accName(object child, BSTR value) => throw Unsupported();
        public void put_accValue(object child, BSTR value) => throw Unsupported();
    }

    private const int AccessibilityInvokeMessage = 0x8000 + 3;
    private const int AccessibilitySelectMessage = 0x8000 + 4;
}
