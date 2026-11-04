using BeBoosted.Application.Abstractions;
using BeBoosted.Application.Drive;
using BeBoosted.Desktop.Tests.Support;
using BeBoosted.Desktop.ViewModels;

namespace BeBoosted.Desktop.Tests.ViewModels;

public sealed class DriveSettingsViewModelTests
{
    private sealed class NoProtector : ISecretProtector
    {
        public bool IsAvailable => false;
        public string Protect(string plaintext) => throw new PlatformNotSupportedException();
        public string? TryUnprotect(string ciphertext) => null;
    }

    private sealed class Rig
    {
        public InMemorySettingsStore Store { get; } = new();
        public FakeDriveAuthorizer Authorizer { get; } = new();
        public FakeDriveClient Client { get; } = new();
        public FakeFileReveal Reveal { get; } = new();
        public DriveConnection Connection { get; }
        public DriveSettingsViewModel Vm { get; }

        public Rig(ISecretProtector? protector = null)
        {
            Connection = new DriveConnection(Store);
            Protector = protector ?? new ReversibleTestProtector();
            Vm = NewVm();
        }

        public ISecretProtector Protector { get; }

        public DriveSettingsViewModel NewVm() => new(
            new DriveConnectionService(Connection, Protector, Authorizer, Client), Connection, Reveal);

        public void Fill()
        {
            Vm.ClientIdEntry = "id-1";
            Vm.ClientSecretEntry = "secret-1";
        }
    }

    public static TheoryData<DriveConnectFailure, string> Failures => new()
    {
        { DriveConnectFailure.TimedOut, "Connection timed out — try again." },
        { DriveConnectFailure.Denied, "Google didn't grant access — try again." },
        { DriveConnectFailure.Rejected, "Google rejected the Client ID or secret — check them and try again." },
        { DriveConnectFailure.Unreachable, "Couldn't reach Google — check your connection and try again." },
        { DriveConnectFailure.MissingClient, "Paste the Client ID and Client secret first." },
    };

    [Fact]
    public async Task Connect_ShowsWaitingThenConnectedAs()
    {
        var rig = new Rig();
        rig.Fill();
        rig.Authorizer.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var run = rig.Vm.ConnectCommand.ExecuteAsync(null);
        Assert.True(rig.Vm.IsWaiting);
        Assert.Equal("Waiting for your browser…", rig.Vm.StatusLine);
        Assert.False(rig.Vm.ConnectCommand.CanExecute(null));

        rig.Authorizer.Gate.SetResult();
        await run;

        Assert.False(rig.Vm.IsWaiting);
        Assert.True(rig.Vm.IsConnected);
        Assert.Equal("Connected as me@example.com", rig.Vm.StatusLine);
        Assert.Equal(string.Empty, rig.Vm.ClientSecretEntry);
        Assert.Equal("id-1", rig.Vm.ClientIdEntry);
        Assert.True(rig.Vm.DisconnectCommand.CanExecute(null));
    }

    [Theory]
    [MemberData(nameof(Failures))]
    public async Task Connect_Failure_ShowsItsSentence(DriveConnectFailure failure, string line)
    {
        var rig = new Rig();
        rig.Fill();
        rig.Authorizer.Failure = new DriveConnectException(failure);

        await rig.Vm.ConnectCommand.ExecuteAsync(null);

        Assert.Equal(line, rig.Vm.StatusLine);
        Assert.False(rig.Vm.IsWaiting);
        Assert.False(rig.Vm.IsConnected);
    }

    [Fact]
    public async Task Connect_UnexpectedFailure_ShowsGenericLineWithoutRawText()
    {
        var rig = new Rig();
        rig.Fill();
        rig.Authorizer.Failure = new InvalidOperationException("secret-boom-detail");

        await rig.Vm.ConnectCommand.ExecuteAsync(null);

        Assert.Equal("Something went wrong connecting — details are in the log.", rig.Vm.StatusLine);
        Assert.False(rig.Vm.IsWaiting);
    }

    [Fact]
    public async Task Cancel_WhileWaiting_ReturnsToNotConnectedSilently()
    {
        var rig = new Rig();
        rig.Fill();
        rig.Authorizer.Gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var run = rig.Vm.ConnectCommand.ExecuteAsync(null);
        Assert.True(rig.Vm.CancelCommand.CanExecute(null));
        rig.Vm.CancelCommand.Execute(null);
        await run;

        Assert.False(rig.Vm.IsWaiting);
        Assert.Equal(string.Empty, rig.Vm.StatusLine);
        Assert.False(rig.Vm.CancelCommand.CanExecute(null));
    }

    [Fact]
    public async Task Disconnect_ClearsAndShowsNotConnected()
    {
        var rig = new Rig();
        rig.Fill();
        await rig.Vm.ConnectCommand.ExecuteAsync(null);
        Assert.True(rig.Vm.IsConnected);

        await rig.Vm.DisconnectCommand.ExecuteAsync(null);

        Assert.False(rig.Vm.IsConnected);
        Assert.False(rig.Connection.IsConnected);
        Assert.Equal(string.Empty, rig.Vm.StatusLine);
        Assert.Equal(["refresh-1"], rig.Authorizer.Revoked);
        Assert.False(rig.Vm.DisconnectCommand.CanExecute(null));
    }

    [Fact]
    public void ExpiredConnection_ShowsSignInExpired()
    {
        var rig = new Rig();
        rig.Connection.SignInExpired = true;

        Assert.Equal("Not connected — sign-in expired.", rig.NewVm().StatusLine);
    }

    [Fact]
    public void ClientId_IsPrefilled_AndSecretIsNeverReadBack()
    {
        var rig = new Rig();
        rig.Connection.ClientId = "saved-id";
        rig.Connection.ProtectedClientSecret = "test:saved-secret";

        var vm = rig.NewVm();

        Assert.Equal("saved-id", vm.ClientIdEntry);
        Assert.Equal(string.Empty, vm.ClientSecretEntry);
    }

    [Fact]
    public void Unavailable_DisablesConnect()
    {
        var rig = new Rig(new NoProtector());
        rig.Fill();

        Assert.False(rig.Vm.IsAvailable);
        Assert.Equal("Google Drive connection is Windows-only for now.", rig.Vm.StatusLine);
        Assert.False(rig.Vm.ConnectCommand.CanExecute(null));
    }

    [Fact]
    public async Task Connect_OpensTheBrowserThroughTheOpener()
    {
        var rig = new Rig();
        rig.Fill();

        await rig.Vm.ConnectCommand.ExecuteAsync(null);

        Assert.Contains(rig.Reveal.Opened, url => url.Contains("accounts.google.com"));
    }
}

/// <summary>
/// What a failed sign-in leaves in the log. In <see cref="GlobalLoggerCollection"/> because
/// it swaps the process-wide Serilog logger to see what was logged.
/// </summary>
[Collection(GlobalLoggerCollection.Name)]
public sealed class DriveSettingsLoggingTests
{
    private sealed class CapturingSink : Serilog.Core.ILogEventSink
    {
        public System.Collections.Concurrent.ConcurrentQueue<Serilog.Events.LogEvent> Events { get; } = new();

        public void Emit(Serilog.Events.LogEvent logEvent) => Events.Enqueue(logEvent);
    }

    /// <summary>Ruling 19: the cause of a named failure reaches the log as a warning; the secret never does.</summary>
    [Fact]
    public async Task Connect_NamedFailure_LogsItsCauseAsAWarning()
    {
        var connection = new DriveConnection(new InMemorySettingsStore());
        var cause = new InvalidOperationException($"Google OAuth request failed (503) ({Guid.NewGuid():N}).");
        var authorizer = new FakeDriveAuthorizer
        {
            Failure = new DriveConnectException(DriveConnectFailure.Unreachable, cause),
        };
        var vm = new DriveSettingsViewModel(
            new DriveConnectionService(connection, new ReversibleTestProtector(), authorizer, new FakeDriveClient()),
            connection, new FakeFileReveal())
        {
            ClientIdEntry = "id-1",
            ClientSecretEntry = "secret-1",
        };
        var sink = new CapturingSink();
        var previous = Serilog.Log.Logger;
        var capturing = new Serilog.LoggerConfiguration().MinimumLevel.Verbose().WriteTo.Sink(sink).CreateLogger();
        Serilog.Log.Logger = capturing;
        try
        {
            await vm.ConnectCommand.ExecuteAsync(null);
        }
        finally
        {
            Serilog.Log.Logger = previous;
            capturing.Dispose();
        }

        Assert.Equal("Couldn't reach Google — check your connection and try again.", vm.StatusLine);
        var logged = Assert.Single(sink.Events, e => ReferenceEquals(e.Exception?.InnerException, cause));
        Assert.Equal(Serilog.Events.LogEventLevel.Warning, logged.Level);
        Assert.DoesNotContain(sink.Events, e => e.RenderMessage().Contains("secret-1", StringComparison.Ordinal));
    }
}
