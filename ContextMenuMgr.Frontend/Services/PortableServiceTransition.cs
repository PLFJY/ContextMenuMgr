#if CONTEXTMENUMGR_IN_PROCESS
using System.ComponentModel;
using System.Diagnostics;
using ServiceController = System.ServiceProcess.ServiceController;
using ContextMenuMgr.Contracts;

namespace ContextMenuMgr.Frontend.Services;

internal static class PortableServiceTransition
{
    internal static bool Prepare(Func<bool> confirmStop, Func<Exception, bool> retry)
        => Prepare(PortableServiceStartup.GetCurrentStatus, Stop, confirmStop, retry, TimeSpan.FromSeconds(20));

    internal static bool Prepare(Func<PortableServiceStatus> getStatus, Action stop,
        Func<bool> confirmStop, Func<Exception, bool> retry, TimeSpan timeout)
    {
        var confirmed = false;
        while (true)
        {
            try
            {
                var timer = Stopwatch.StartNew();
                var stopRequested = false;
                while (true)
                {
                    var status = getStatus();
                    if (status is PortableServiceStatus.Absent or PortableServiceStatus.Stopped) return true;
                    if (timer.Elapsed >= timeout)
                        throw new TimeoutException($"Waiting for {ServiceMetadata.ServiceName} to stop timed out. Last SCM status: {status}.");

                    if (!stopRequested && status is PortableServiceStatus.Running or PortableServiceStatus.Paused)
                    {
                        if (!confirmed)
                        {
                            if (!confirmStop()) return false;
                            confirmed = true;
                            timer.Restart();
                            continue; // Recheck SCM after the dialog.
                        }
                        stop();
                        stopRequested = true;
                    }
                    Thread.Sleep(200);
                }
            }
            catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or TimeoutException)
            {
                if (!retry(ex)) return false;
            }
        }
    }

    private static void Stop()
    {
        using var service = new ServiceController(ServiceMetadata.ServiceName);
        try { service.Stop(stopDependentServices: false); }
        catch (InvalidOperationException ex) when (ex.InnerException is Win32Exception { NativeErrorCode: 1060 or 1062 })
        {
            // An independent stop or removal won the race. The caller still
            // reads SCM again to verify that it can proceed.
        }
    }
}
#endif
