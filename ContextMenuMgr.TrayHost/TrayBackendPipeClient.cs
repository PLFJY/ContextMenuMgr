using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Text.Json;
using ContextMenuMgr.Contracts;

namespace ContextMenuMgr.TrayHost;

/// <summary>
/// Represents the tray Backend Pipe Client.
/// </summary>
internal sealed class TrayBackendPipeClient : IAsyncDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly object _sync = new();
    private CancellationTokenSource? _loopCts;
    private Task? _loopTask;

    public event EventHandler<BackendNotification>? NotificationReceived;

    public event EventHandler? BackendUnavailable;

    /// <summary>
    /// Executes start.
    /// </summary>
    public void Start()
    {
        lock (_sync)
        {
            if (_loopTask is not null && !_loopTask.IsCompleted)
            {
                return;
            }

            _loopCts = new CancellationTokenSource();
            _loopTask = Task.Run(() => NotificationLoopAsync(_loopCts.Token), CancellationToken.None);
        }
    }

    public async Task RequestBackendShutdownAsync(CancellationToken cancellationToken)
        => _ = await SendRequestAsync(new PipeRequest { Command = PipeCommand.RequestShutdown }, cancellationToken);

    public async Task<InterceptionSettings> GetInterceptionSettingsAsync(CancellationToken cancellationToken)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(TimeSpan.FromSeconds(2));
        var response = await SendRequestAsync(new PipeRequest { Command = PipeCommand.GetInterceptionSettings }, budget.Token);
        return response.InterceptionSettings ?? throw new InvalidDataException("The backend did not report interception settings.");
    }

    public async Task<InterceptionSettings> SetInterceptionSettingAsync(string name, bool enabled, CancellationToken cancellationToken)
    {
        var response = await SendRequestAsync(new PipeRequest { Command = PipeCommand.SetInterceptionSetting,
            ScopeValue = name, Enable = enabled, ClientOperationId = Guid.NewGuid() }, cancellationToken);
        return response.InterceptionSettings ?? throw new InvalidDataException("The backend did not report interception settings.");
    }

    private static async Task<PipeResponse> SendRequestAsync(PipeRequest request, CancellationToken cancellationToken)
    {
        using var budget = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        budget.CancelAfter(TimeSpan.FromSeconds(10));
        var token = budget.Token;
        using var stream = new NamedPipeClientStream(".", PipeConstants.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
        await stream.ConnectAsync(2000, token);
        stream.ReadMode = PipeTransmissionMode.Byte;
        using var reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false, leaveOpen: true);
        using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };
        var envelope = new PipeEnvelope
        {
            MessageType = PipeMessageType.Request, CorrelationId = Guid.NewGuid(), Request = request
        };
        await writer.WriteLineAsync(JsonSerializer.Serialize(envelope, JsonOptions)).WaitAsync(token);
        var line = await reader.ReadLineAsync().WaitAsync(token)
            ?? throw new EndOfStreamException("The backend closed before responding.");
        var reply = JsonSerializer.Deserialize<PipeEnvelope>(line, JsonOptions);
        if (reply?.MessageType != PipeMessageType.Response || reply.CorrelationId != envelope.CorrelationId
            || reply.Response is not { } response)
            throw new InvalidDataException("Invalid backend response.");
        if (!response.Success) throw new InvalidOperationException(response.Message);
        return response;
    }

    /// <summary>
    /// Releases resources used by the current instance.
    /// </summary>
    public async ValueTask DisposeAsync()
    {
        CancellationTokenSource? cts;
        Task? task;
        lock (_sync)
        {
            cts = _loopCts;
            task = _loopTask;
            _loopCts = null;
            _loopTask = null;
        }

        cts?.Cancel();
        if (task is not null)
        {
            try
            {
                await task;
            }
            catch
            {
            }
        }

        cts?.Dispose();
    }

    private async Task NotificationLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            using var stream = new NamedPipeClientStream(".", PipeConstants.PipeName, PipeDirection.InOut, PipeOptions.Asynchronous);
            await stream.ConnectAsync(5000, cancellationToken);
            stream.ReadMode = PipeTransmissionMode.Byte;

            using var reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false, leaveOpen: true);
            using var writer = new StreamWriter(stream, new UTF8Encoding(false), leaveOpen: true) { AutoFlush = true };

            var subscriptionEnvelope = new PipeEnvelope
            {
                MessageType = PipeMessageType.Request,
                CorrelationId = Guid.NewGuid(),
                Request = new PipeRequest { Command = PipeCommand.SubscribeTrayHost }
            };

            await writer.WriteLineAsync(JsonSerializer.Serialize(subscriptionEnvelope, JsonOptions)).WaitAsync(cancellationToken);
            var ackLine = await reader.ReadLineAsync().WaitAsync(cancellationToken);
            if (ackLine is null)
            {
                throw new InvalidOperationException("The backend pipe closed before acknowledging the notification subscription.");
            }

            while (!cancellationToken.IsCancellationRequested)
            {
                var line = await reader.ReadLineAsync().WaitAsync(cancellationToken);
                if (line is null)
                {
                    break;
                }

                var envelope = JsonSerializer.Deserialize<PipeEnvelope>(line, JsonOptions);
                if (envelope?.MessageType == PipeMessageType.Notification && envelope.Notification is not null)
                {
                    NotificationReceived?.Invoke(this, envelope.Notification);
                }
            }
        }
        catch (OperationCanceledException)
        {
        }
        catch
        {
            BackendUnavailable?.Invoke(this, EventArgs.Empty);
        }

        if (!cancellationToken.IsCancellationRequested)
        {
            BackendUnavailable?.Invoke(this, EventArgs.Empty);
        }
    }
}
