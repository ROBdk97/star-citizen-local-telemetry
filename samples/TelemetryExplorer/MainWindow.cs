using System.Runtime.Versioning;
using Aprillz.MewUI;
using Aprillz.MewUI.Controls;
using ROBdk97.ScLocalTelemetry;
using ROBdk97.ScLocalTelemetry.Actions;
using ROBdk97.ScLocalTelemetry.Client;
using ROBdk97.ScLocalTelemetry.Dynamic;
using ROBdk97.ScLocalTelemetry.Fields;
using ROBdk97.ScLocalTelemetry.Protocol;
using ROBdk97.ScLocalTelemetry.Setup;
using ROBdk97.ScLocalTelemetry.Streaming;

namespace TelemetryExplorer;

[SupportedOSPlatform("windows")]
internal sealed class MainWindow : IAsyncDisposable
{
    private const string AllSections = "(all sections)";
    private const string AllCategories = "(all categories)";

    private TelemetrySession _session = null!;
    private readonly Uri _address;
    private readonly PasswordBox _passphrase;
    private readonly TelemetryModel _model = new();
    private readonly DynamicTelemetryModel _dynamic = new();
    private readonly ActionCatalogModel _actionCatalog = new();
    private readonly CaptureModel _capture = new();
    private readonly CancellationTokenSource _stop = new();

    private readonly List<FieldRow> _fieldRows = [];
    private readonly List<GameAction> _actionRows = [];
    private readonly List<LogEntry> _logRows = [];
    private readonly ItemsView<FieldRow> _fieldsView;
    private readonly ItemsView<GameAction> _actionsView;
    private readonly ItemsView<GameToggle> _mappedActionsView;
    private readonly ItemsView<LogEntry> _logView;
    private readonly List<CatalogRow> _catalogRows = [];
    private readonly ItemsView<CatalogRow> _catalogView;
    private readonly List<CatalogRow> _replayRows = [];
    private readonly ItemsView<CatalogRow> _replayView;
    private string _catalogFilter = "";
    private TelemetryDisplaySurface _catalogSurface;
    private ModelSnapshot? _catalogSnapshot;
    private bool _catalogDirty = true;
    private long _shownCaptureVersion = -1;
    private TextBox _capturePath = null!;
    private TextBlock _captureStatus = null!;
    private MultiLineTextBox _captureJson = null!;
    private Button _recordButton = null!;
    private Button _replayButton = null!;
    private Button _stopCaptureButton = null!;
    private Button _retryButton = null!;
    private Button _disconnectButton = null!;
    private Task _watchTask = Task.CompletedTask;
    private DispatcherTimer? _refreshTimer;
    private DispatcherTimer? _profileTimer;
    private readonly ProfileLookupModel _profileLookup = new();
    private Action? _passwordChanged;
    private bool _disconnecting;
    private bool _authenticationRejected;
    private TelemetrySnapshot? _mappedSnapshot;

    private IReadOnlyList<GameAction> _actions = [];
    private string _actionSource = "not loaded";
    private ActionCatalogState? _shownActionCatalog;
    private string _section = AllSections;
    private string _fieldFilter = "";
    private string _actionFilter = "";
    private string _category = AllCategories;
    private GameAction? _selectedAction;
    private GameToggle? _selectedToggle;
    private long _shownVersion = -1;
    private long _shownDynamicVersion = -1;
    private bool _triggering;
    private bool _loadingActions;

    private Window _window = null!;
    private TextBlock _status = null!;
    private TreeView _sectionTree = null!;
    private MultiLineTextBox _json = null!;
    private TextBlock _selectedText = null!;
    private NumericUpDown _hold = null!;
    private Button _triggerButton = null!;
    private Button _refreshActionsButton = null!;
    private Button _mappedToggleButton = null!;
    private TextBlock _mappedSelection = null!;
    private TextBlock _mappedResult = null!;
    private ComboBox _categoryBox = null!;
    private IReadOnlyList<string> _shownSections = [];
    private TextBox _dynamicPath = null!;
    private TextBlock _dynamicSchema = null!;
    private TextBlock _dynamicStatus = null!;
    private MultiLineTextBox _dynamicJson = null!;

    private StarCitizenInstallation? _installation;
    private GameChannel? _setupChannel;
    private TextBox _installPath = null!;
    private ComboBox _channelBox = null!;
    private TextBlock _setupStatus = null!;

    public MainWindow(Uri address, string? passphrase)
    {
        _address = address;
        _passphrase = new PasswordBox().Width(420).MaxLength(128);
        _passphrase.Password = passphrase ?? "";
        _fieldsView = new ItemsView<FieldRow>(_fieldRows, r => r.Path, r => r.Path);
        _actionsView = new ItemsView<GameAction>(_actionRows, a => a.Name, a => a.Name);
        _mappedActionsView = new ItemsView<GameToggle>(GameToggles.Known.ToList(), t => t.Id, t => t.Name);
        _logView = new ItemsView<LogEntry>(_logRows, e => e.Text, e => e);
        _catalogView = new ItemsView<CatalogRow>(_catalogRows, r => r.Id, r => r.Id);
        _replayView = new ItemsView<CatalogRow>(_replayRows, r => r.Id, r => r.Id);
    }

    public Window Build()
    {
        _window = new Window()
            .Title("Star Citizen Local Telemetry Explorer")
            .Resizable(1200, 800, minWidth: 800, minHeight: 500);
        ShowConnection();
        _window.Closed += () =>
        {
            _refreshTimer?.Stop();
            _profileTimer?.Stop();
            _profileLookup.Cancel();
            _stop.Cancel();
            _actionCatalog.SetConnection(false);
            _passphrase.Password = "";
            _dynamic.Dispose();
            _model.StreamStopped("Stopped");
        };
        return _window;
    }

    private void ShowConnection()
    {
        var validation = new TextBlock().Text("");
        if (_passwordChanged is not null) _passphrase.PasswordChanged -= _passwordChanged;
        var channelPath = new TextBox().Width(420).Placeholder(@"Optional channel folder, e.g. C:\Games\StarCitizen\PTU");
        var readProfile = new Button().Content("Read passphrase from local game profile");
        var applyingProfile = false;
        _passwordChanged = () =>
        {
            if (applyingProfile) return;
            _profileTimer?.Stop();
            _profileLookup.Cancel();
            readProfile.IsEnabled = true;
            validation.Text = "Passphrase edited; channel is unknown.";
        };
        _passphrase.PasswordChanged += _passwordChanged;
        readProfile.OnClick(() => StartProfileLookup(automatic: false));
        _profileTimer = new DispatcherTimer().IntervalMs(100).OnTick(CompleteProfileLookup);
        _window.Content = new StackPanel().Spacing(12).Margin(24).Children(
                new TextBlock().Text("Connect to Star Citizen telemetry").Bold(),
                new TextBlock().Text($"Endpoint: {_address}"),
                new TextBlock().Text("The local game profile is read automatically; you can also enter a passphrase."),
                channelPath,
                readProfile,
                _passphrase,
                new TextBlock().Text("The passphrase is masked and not saved by Explorer. Connect only to a trusted endpoint."),
                validation,
                new Button().Content("Connect").OnClick(() =>
                {
                    var passphrase = _passphrase.Password.Trim();
                    if (string.IsNullOrEmpty(passphrase))
                    {
                        validation.Text = "Enter the game's telemetry passphrase.";
                        return;
                    }
                    try
                    {
                        _session = new TelemetrySession(new StarCitizenTelemetryOptions
                        {
                            Address = _address,
                            Passphrase = TelemetryPassphrase.Parse(passphrase)?.Value,
                            InitialConnectDelay = _authenticationRejected ? TimeSpan.FromSeconds(1) : TimeSpan.Zero
                        });
                    }
                    catch (ArgumentException)
                    {
                        validation.Text = "Use 1-128 printable ASCII characters without leading or trailing spaces.";
                        return;
                    }
                    StopProfileLookup();
                    _passphrase.Password = "";
                    ShowExplorer();
                }),
                new Button().Content("Open capture offline").OnClick(() => { StopProfileLookup(); ShowExplorer(offline: true); }));
        StartProfileLookup(automatic: true);

        void StartProfileLookup(bool automatic)
        {
            var started = _profileLookup.Start(automatic, _passphrase.Password, channelPath.Text, async (path, token) =>
            {
                path = path.Trim().Trim('"');
                return path.Length == 0
                    ? await TelemetryProfilePassphrase.FindAsync(token).ConfigureAwait(false)
                    : TelemetryProfilePassphrase.Read(new GameChannel(Path.GetFileName(path), path, null));
            }, _stop.Token);
            if (!started)
            {
                validation.Text = "Using the provided passphrase. You can read a local profile instead.";
                return;
            }
            readProfile.IsEnabled = false;
            validation.Text = "Looking for a local game profile...";
            _profileTimer!.Start();
        }

        void CompleteProfileLookup()
        {
            var result = _profileLookup.Poll(_passphrase.Password, channelPath.Text);
            if (result is null) return;
            _profileTimer!.Stop();
            readProfile.IsEnabled = true;
            if (result is { Status: ProfileLookupStatus.Found, Credential: { } credential })
            {
                applyingProfile = true;
                try { _passphrase.Password = credential.Passphrase.Value; }
                finally { applyingProfile = false; }
                var channel = Path.GetFileName(Path.TrimEndingDirectorySeparator(credential.ChannelPath));
                validation.Text = $"Channel: {channel} ({credential.ChannelPath}). Check the endpoint, then press Connect.";
            }
            else validation.Text = result.Status switch
            {
                ProfileLookupStatus.NotFound => "No valid profile passphrase found. Enter the channel folder or paste it manually.",
                ProfileLookupStatus.Failed => "Could not read the profile. Check the channel folder or paste the passphrase manually.",
                _ => "Input changed; the profile result was not applied."
            };
        }

        void StopProfileLookup()
        {
            _profileTimer?.Stop();
            _profileLookup.Cancel();
        }
    }

    private void ShowExplorer(bool offline = false)
    {
        if (offline)
        {
            _passphrase.Password = "";
            _session = new TelemetrySession(new StarCitizenTelemetryOptions { Address = _address });
            _model.StreamStopped("Offline; use Capture to replay a file.");
        }
        _disconnecting = false;
        _shownVersion = -1;
        _shownDynamicVersion = -1;
        _shownCaptureVersion = -1;
        _shownActionCatalog = null;
        _shownSections = [];
        _section = AllSections;
        _fieldFilter = "";
        _actionFilter = "";
        _catalogFilter = "";
        _catalogSurface = TelemetryDisplaySurface.Title;
        _catalogDirty = true;
        _status = new TextBlock().Text(offline ? "Offline; use Capture to replay a file." : "Starting…");
        _retryButton = new Button().Content("Retry now").OnClick(() => _session.ReconnectNow());
        _retryButton.IsEnabled = false;
        _disconnectButton = new Button().Content("Disconnect / change passphrase").OnClick(() => _ = DisconnectAsync());
        var tabs = new TabControl()
                    .Tab("Telemetry", BuildTelemetryTab())
                    .Tab("Field catalog", BuildCatalogTab())
                    .Tab("Capture", BuildCaptureTab())
                    .Tab("Actions", BuildActionsTab())
                    .Tab("Mapped actions", BuildMappedActionsTab())
                    .Tab("Log", BuildLogTab())
                    .Tab("Raw JSON", BuildJsonTab())
                    .Tab("Dynamic", BuildDynamicTab())
                    .Tab("Setup", BuildSetupTab());
        tabs.SelectedIndex = offline ? 2 : 0;
        _window.Content = new DockPanel().Spacing(6).Margin(8).Children(
                new StackPanel().Horizontal().Spacing(8).DockTo(Dock.Top).Children(_retryButton, _disconnectButton),
                _status.DockTo(Dock.Bottom),
                tabs);
        ApplyActionFilter();
        RefreshActionCatalog();
        _watchTask = offline ? Task.CompletedTask : WatchSessionAsync();
        _ = LocateGameAsync();
        _refreshTimer = new DispatcherTimer().IntervalMs(250).OnTick(Refresh);
        _refreshTimer.Start();
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        _refreshTimer?.Stop();
        _actionCatalog.SetConnection(false);
        _dynamic.Dispose();
        await _capture.DisposeAsync().ConfigureAwait(false);
        if (_session is not null)
            await _session.DisposeAsync().ConfigureAwait(false);
        await _watchTask.ConfigureAwait(false);
        _stop.Dispose();
    }

    private async Task DisconnectAsync()
    {
        if (_disconnecting) return;
        _disconnecting = true;
        _disconnectButton.IsEnabled = false;
        _retryButton.IsEnabled = false;
        _refreshTimer?.Stop();
        _actionCatalog.SetConnection(false);
        _dynamic.Stop();
        await _capture.StopAsync();
        await _session.DisposeAsync();
        await _watchTask;
        _model.StreamStopped("Not connected");
        _selectedAction = null;
        _selectedToggle = null;
        _mappedSnapshot = null;
        ShowConnection();
    }

    private Element BuildCatalogTab()
    {
        var selection = new TextBlock().Text("Select a field for enum values and action bindings.");
        return new DockPanel().Spacing(6).Children(
            new StackPanel().Spacing(6).DockTo(Dock.Top).Children(
                new TextBlock().Text("Bundled SDK catalog, including derived readings. Latest partial frame only; missing values are --, not zero."),
                new StackPanel().Horizontal().Spacing(8).Children(
                    new TextBox().Width(360).Placeholder("Search paths, labels or values").OnTextChanged(text =>
                    {
                        _catalogFilter = text;
                        _catalogDirty = true;
                    }),
                    new ComboBox().Width(160).Items(["Title", "Touch", "Compact"]).SelectedIndex(0)
                        .OnSelectionChanged(item =>
                        {
                            _catalogSurface = Enum.TryParse<TelemetryDisplaySurface>(item as string, out var surface)
                                ? surface : TelemetryDisplaySurface.Title;
                            _catalogDirty = true;
                        }))),
            selection.DockTo(Dock.Bottom),
            CatalogGrid(_catalogView).OnSelectionChanged(item =>
            {
                selection.Text = item is CatalogRow row
                    ? $"{row.Id} | Actions: {EmptyAsNone(row.Bindings)} | Enum: {EmptyAsNone(row.States)}"
                    : "Select a field for enum values and action bindings.";
            }));
    }

    private static GridView CatalogGrid(ItemsView<CatalogRow> rows) =>
        new GridView().ZebraStriping().Columns(
            new GridViewColumn<CatalogRow>().Header("SDK field ID").Width(GridLength.Star, 300, double.PositiveInfinity)
                .Text(r => r.Id).SortBy(r => r.Id, StringComparer.Ordinal),
            new GridViewColumn<CatalogRow>().Header("Label").Width(180).Text(r => r.Label),
            new GridViewColumn<CatalogRow>().Header("Formatted value").Width(230).Text(r => r.Value),
            new GridViewColumn<CatalogRow>().Header("Kind").Width(110).Text(r => r.Kind))
            .ItemsSource(rows);

    private static string EmptyAsNone(string text) => text.Length == 0 ? "(none)" : text;

    private Element BuildCaptureTab()
    {
        _capturePath = new TextBox().Width(540).Placeholder(@"C:\Captures\flight.capture");
        _captureStatus = new TextBlock().Text("Stopped");
        _captureJson = new MultiLineTextBox().IsReadOnly(true).FontFamily("Consolas");
        var interval = new NumericUpDown().Minimum(1).Maximum(60_000).Value(50).IsInteger(true).Width(100);
        _recordButton = new Button().Content("Record live").OnClick(() => StartCapture(replay: false, TimeSpan.Zero));
        _replayButton = new Button().Content("Replay file").OnClick(() => StartCapture(replay: true, TimeSpan.FromMilliseconds(interval.Value)));
        _stopCaptureButton = new Button().Content("Stop / flush").OnClick(() => _ = _capture.StopAsync());
        return new DockPanel().Spacing(6).Children(
            new StackPanel().Spacing(6).DockTo(Dock.Top).Children(
                _capturePath,
                new StackPanel().Horizontal().Spacing(8).Children(
                    _recordButton, _replayButton, _stopCaptureButton,
                    new TextBlock().Text("Replay interval (ms):"), interval),
                new TextBlock().Text("Recording never overwrites a file. Captures contain player, contract and location data, but no passphrase."),
                new TextBlock().Text("Replay is read-only and isolated from live telemetry/actions. Uses a fixed interval, not original timing."),
                _captureStatus),
            new TabControl().Tab("Replay fields", CatalogGrid(_replayView)).Tab("Replay protobuf JSON", _captureJson));
    }

    private void StartCapture(bool replay, TimeSpan interval)
    {
        if (_disconnecting || _capture.GetSnapshot().Active) return;
        var path = _capturePath.Text.Trim().Trim('"');
        if (path.Length == 0)
        {
            _captureStatus.Text = "Enter a capture file path.";
            return;
        }
        try
        {
            if (replay) _capture.Replay(path, interval);
            else if (_session.Current.Status == TelemetryStreamEventKind.Connected) _capture.Record(path, _session);
            RefreshCapture();
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException)
        {
            _captureStatus.Text = ex.Message;
        }
    }

    private void RefreshCapture()
    {
        var snapshot = _capture.GetSnapshot();
        _recordButton.IsEnabled = !_disconnecting && !snapshot.Active &&
            _session.Current.Status == TelemetryStreamEventKind.Connected;
        _replayButton.IsEnabled = !_disconnecting && !snapshot.Active;
        _stopCaptureButton.IsEnabled = snapshot.Active;
        _capturePath.IsEnabled = !snapshot.Active;
        if (snapshot.Version == _shownCaptureVersion) return;
        _shownCaptureVersion = snapshot.Version;
        _captureStatus.Text = $"{snapshot.Status} | {snapshot.Frames} frames | {snapshot.Bytes:N0} bytes";
        _captureJson.Text = snapshot.Json;
        _replayRows.Clear();
        _replayRows.AddRange(snapshot.Fields);
        _replayView.Invalidate();
    }

    private Element BuildTelemetryTab()
    {
        _sectionTree = new TreeView()
            .ItemsSource([new TreeViewNode(AllSections, [], AllSections)])
            .OnSelectedNodeChanged(node =>
            {
                _section = node?.Tag as string ?? AllSections;
                ApplyFieldFilter();
            });

        var grid = new GridView()
            .ZebraStriping()
            .Columns(
                new GridViewColumn<FieldRow>().Header("Field").Width(GridLength.Star, 220, double.PositiveInfinity)
                    .Text(r => _section == AllSections ? r.Path : r.Path[(r.Section.Length + 1)..]).SortBy(r => r.Path, StringComparer.Ordinal),
                new GridViewColumn<FieldRow>().Header("Value").Width(220).Text(r => r.Value),
                new GridViewColumn<FieldRow>().Header("Type").Width(130).Text(r => r.Type),
                new GridViewColumn<FieldRow>().Header("Changed").Width(110).Text(FormatAge).SortBy(r => r.LastChanged, null))
            .ItemsSource(_fieldsView);

        return new SplitPanel().Horizontal()
            .First(_sectionTree)
            .Second(new DockPanel().Spacing(6).Children(
                new TextBox().Placeholder("Filter fields or values…")
                    .OnTextChanged(text =>
                    {
                        _fieldFilter = text;
                        ApplyFieldFilter();
                    })
                    .DockTo(Dock.Top),
                grid))
            .FirstLength(new GridLength(200));
    }

    private Element BuildActionsTab()
    {
        _categoryBox = new ComboBox()
            .Width(240)
            .Items([AllCategories])
            .SelectedIndex(0)
            .OnSelectionChanged(item =>
            {
                _category = item as string ?? AllCategories;
                ApplyActionFilter();
            });

        _selectedText = new TextBlock().Text("Select an action.").Bold();
        _hold = new NumericUpDown().Minimum(0).Maximum(10_000).Value(0).IsInteger(true).SmallChange(50).Width(120);
        _hold.IsEnabled = false;
        _triggerButton = new Button().Content("Trigger").OnClick(() => _ = TriggerSelectedAsync());
        _triggerButton.IsEnabled = false;
        _refreshActionsButton = new Button().Content("Refresh actions").OnClick(() => _ = LoadActionsAsync());
        _refreshActionsButton.IsEnabled = false;

        var grid = new GridView()
            .ZebraStriping()
            .Columns(
                new GridViewColumn<GameAction>().Header("Action").Width(GridLength.Star, 260, double.PositiveInfinity)
                    .Text(a => a.Name).SortBy(a => a.Name, StringComparer.Ordinal),
                new GridViewColumn<GameAction>().Header("Category").Width(220)
                    .Text(a => a.Category).SortBy(a => a.Category, StringComparer.Ordinal),
                new GridViewColumn<GameAction>().Header("Holdable").Width(90).Text(a => a.Holdable ? "yes" : ""))
            .ItemsSource(_actionsView)
            .OnSelectionChanged(item => SelectAction(item as GameAction));
        grid.ItemDoubleClicked += item =>
        {
            SelectAction(item as GameAction);
            _ = TriggerSelectedAsync();
        };

        return new DockPanel().Spacing(6).Children(
            new StackPanel().Horizontal().Spacing(8).DockTo(Dock.Top).Children(
                new TextBox().Width(320).Placeholder("Search actions…").OnTextChanged(text =>
                {
                    _actionFilter = text;
                    ApplyActionFilter();
                }),
                _categoryBox,
                _refreshActionsButton),
            new StackPanel().Horizontal().Spacing(8).DockTo(Dock.Bottom).Children(
                _selectedText,
                new TextBlock().Text("Hold (ms):"),
                _hold,
                _triggerButton,
                new TextBlock().Text("Triggering sends the action to the game immediately.")),
            grid);
    }

    private Element BuildMappedActionsTab()
    {
        _mappedSelection = new TextBlock().Text("Select a mapping.").Bold();
        _mappedResult = new TextBlock().Text("").Height(24);
        _mappedToggleButton = new Button().Content("Toggle").OnClick(() => _ = TriggerMappedAsync());
        UpdateMappedActionButtons();
        return new DockPanel().Spacing(6).Children(
            new TextBlock().Text(
                $"{GameToggles.Known.Count} telemetry-backed action mappings. Select a row to request the opposite of its reported state. " +
                "Unknown states cannot be toggled.").DockTo(Dock.Top),
            new StackPanel().Spacing(6).DockTo(Dock.Bottom).Children(
                new StackPanel().Horizontal().Spacing(8).Children(
                    _mappedSelection, _mappedToggleButton,
                    new TextBlock().Text("Sends an action immediately; reported state updates only from telemetry.")),
                _mappedResult),
            new GridView()
                .ZebraStriping()
                .Columns(
                    new GridViewColumn<GameToggle>().Header("Mapping").Width(200)
                        .Text(t => t.Name).SortBy(t => t.Name, StringComparer.Ordinal),
                    new GridViewColumn<GameToggle>().Header("Group").Width(100)
                        .Text(t => t.Category).SortBy(t => t.Category, StringComparer.Ordinal),
                    new GridViewColumn<GameToggle>().Header("Reported state").Width(120)
                        .Text(t => MappedActionText.State(t,
                            _mappedSnapshot is { } snapshot ? t.GetStateFromSnapshot(snapshot) : null)),
                    new GridViewColumn<GameToggle>().Header("On action").Width(340).Text(t => t.OnAction),
                    new GridViewColumn<GameToggle>().Header("Off action").Width(340).Text(t => t.OffAction))
                .ItemsSource(_mappedActionsView)
                .OnSelectionChanged(item =>
                {
                    _selectedToggle = item as GameToggle;
                    _mappedSelection.Text = _selectedToggle?.Name ?? "Select a mapping.";
                    _mappedResult.Text = "";
                    UpdateMappedActionButtons();
                }));
    }

    private void UpdateMappedActionButtons()
    {
        var state = _selectedToggle?.GetStateFromSnapshot(_session.Current);
        _mappedToggleButton.Content(MappedActionText.ToggleButton(_selectedToggle, state));
        var actionName = state switch
        {
            true => _selectedToggle!.OffAction,
            false => _selectedToggle!.OnAction,
            null => null
        };
        _mappedToggleButton.IsEnabled = !_triggering && !_loadingActions &&
            actionName is not null && CanTriggerAction(actionName);
    }

    private async Task TriggerMappedAsync()
    {
        if (_selectedToggle is not { } toggle || _triggering || _loadingActions) return;
        var state = toggle.GetStateFromSnapshot(_session.Current);
        if (state is null) return;
        var actionName = state.Value ? toggle.OffAction : toggle.OnAction;
        if (!CanTriggerAction(actionName)) return;
        _triggering = true;
        _triggerButton.IsEnabled = false;
        UpdateMappedActionButtons();
        _mappedResult.Text = $"Sending {actionName}...";
        try
        {
            var result = await _session.TriggerActionAsync(actionName, cancellationToken: _stop.Token);
            _model.LogAction(actionName, null, result);
            _mappedResult.Text = $"{actionName}: {result.Status}. Check the reported telemetry state.";
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _model.LogAction(actionName, null, null, $"error: {ex.Message}");
            _mappedResult.Text = $"{actionName}: error: {ex.Message}";
        }
        finally
        {
            _triggering = false;
            _triggerButton.IsEnabled = _selectedAction is { } selected && CanTriggerAction(selected.Name);
            UpdateMappedActionButtons();
        }
    }

    private Element BuildLogTab() =>
        new GridView()
            .ZebraStriping()
            .Columns(
                new GridViewColumn<LogEntry>().Header("Time").Width(110).Text(e => e.Time.ToLocalTime().ToString("HH:mm:ss.fff")),
                new GridViewColumn<LogEntry>().Header("Kind").Width(110).Text(e => e.Kind),
                new GridViewColumn<LogEntry>().Header("Details").Width(GridLength.Star, 300, double.PositiveInfinity).Text(e => e.Text))
            .ItemsSource(_logView);

    private Element BuildJsonTab()
    {
        _json = new MultiLineTextBox().IsReadOnly(true).FontFamily("Consolas");
        return new DockPanel().Spacing(6).Children(
            new Button().Content("Refresh").OnClick(() => _json.Text = _model.GetSnapshot().Json).DockTo(Dock.Top),
            _json);
    }

    private Element BuildDynamicTab()
    {
        _dynamicPath = new TextBox().Width(560).Placeholder(@"C:\Program Files\Roberts Space Industries\StarCitizen\PTU\Bin64\StarCitizen.exe");
        _dynamicSchema = new TextBlock().Text("No schema selected");
        _dynamicStatus = new TextBlock().Text("Stopped");
        _dynamicJson = new MultiLineTextBox().IsReadOnly(true).FontFamily("Consolas");
        return new DockPanel().Spacing(6).Children(
            new StackPanel().Spacing(6).DockTo(Dock.Top).Children(
                new StackPanel().Horizontal().Spacing(8).Children(
                    new Button().Content("Start bundled schema").OnClick(() =>
                        _dynamic.Start("bundled", _ => Task.FromResult(DynamicTelemetrySchema.Bundled), _session)),
                    new Button().Content("Start selected channel").OnClick(StartDynamicChannel),
                    new Button().Content("Stop").OnClick(() => _dynamic.Stop()),
                    new TextBlock().Text("Select the channel on the Setup tab.")),
                new StackPanel().Horizontal().Spacing(8).Children(
                    _dynamicPath,
                    new Button().Content("Start executable").OnClick(StartDynamicExecutable)),
                _dynamicSchema,
                _dynamicStatus,
                new TextBlock().Text("Shows the latest raw frame from the shared session; missing sections are not merged.")),
            _dynamicJson);
    }

    private void StartDynamicChannel()
    {
        if (_setupChannel is not { } channel || _installation is not { } installation)
        {
            _dynamic.Stop("Choose an installed channel on the Setup tab first.");
            return;
        }
        _dynamic.Start($"{channel.Name} ({channel.ExecutablePath})",
            token => DynamicTelemetrySchema.FromChannelAsync(channel.Name, installation.RootPath, token), _session);
    }

    private void StartDynamicExecutable()
    {
        var path = _dynamicPath.Text.Trim().Trim('"');
        if (path.Length == 0)
        {
            _dynamic.Stop("Enter the path to StarCitizen.exe.");
            return;
        }
        _dynamic.Start(path, _ => Task.FromResult(DynamicTelemetrySchema.FromExecutable(path)), _session);
    }

    private Element BuildSetupTab()
    {
        _installPath = new TextBox().Width(420).Placeholder(@"Install folder, e.g. C:\Program Files\Roberts Space Industries\StarCitizen");
        _channelBox = new ComboBox().Width(160).OnSelectionChanged(item =>
        {
            _setupChannel = _installation?.FindChannel(item as string ?? "");
            ShowSetupStatus();
        });
        _setupStatus = new TextBlock().Text("Looking for Star Citizen…");

        return new StackPanel().Spacing(10).Children(
            new StackPanel().Horizontal().Spacing(8).Children(
                new TextBlock().Text("Installation:"),
                _installPath,
                new Button().Content("Use folder").OnClick(UseInstallPath),
                new Button().Content("Find automatically").OnClick(() => _ = LocateGameAsync())),
            new StackPanel().Horizontal().Spacing(8).Children(
                new TextBlock().Text("Channel:"),
                _channelBox,
                new Button().Content("Refresh").OnClick(ShowSetupStatus)),
            new TextBlock().Text(
                "Enable Game Telemetry in the game's FOIP options. Enable Game Telemetry Actions to use actions; " +
                "Game Telemetry Debug Info is optional. This tab selects the installation for dynamic schema decoding."),
            _setupStatus);
    }

    private async Task LocateGameAsync()
    {
        _setupStatus.Text = "Looking for Star Citizen…";
        try
        {
            ShowInstallation(await StarCitizenLocator.FindAsync(_stop.Token));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _setupStatus.Text = $"Search failed: {ex.Message}";
        }
    }

    private void UseInstallPath()
    {
        var path = _installPath.Text.Trim();
        if (path.Length == 0) return;
        ShowInstallation(StarCitizenLocator.FromPath(path));
    }

    private void ShowInstallation(StarCitizenInstallation? installation)
    {
        _installation = installation;
        if (installation is null || installation.Channels.Count == 0)
        {
            _setupChannel = null;
            _channelBox.Items([]);
            _setupStatus.Text = "Star Citizen was not found. Enter the install folder (the one containing LIVE or PTU).";
            return;
        }

        _installPath.Text = installation.RootPath;
        var names = installation.Channels.Select(c => c.Name).ToArray();
        var preferred = Array.FindIndex(names, n => n.Equals("PTU", StringComparison.OrdinalIgnoreCase));
        _channelBox.Items(names).SelectedIndex(preferred < 0 ? 0 : preferred);
        _setupChannel = installation.Channels[preferred < 0 ? 0 : preferred];
        ShowSetupStatus();
    }

    private void ShowSetupStatus()
    {
        if (_setupChannel is not { } channel)
        {
            _setupStatus.Text = "Select an installed channel to inspect its game version.";
            return;
        }
        try
        {
            _setupStatus.Text = SetupStatusText.Describe(channel, TelemetrySchema.CheckGameVersion(channel));
        }
        catch (Exception ex)
        {
            _setupStatus.Text = $"Could not read the game version: {ex.Message}";
        }
    }

    private bool CanTriggerAction(string actionName) =>
        _session.Current.Status == TelemetryStreamEventKind.Connected && _actionCatalog.CanTrigger(actionName);

    private Task LoadActionsAsync() => _actionCatalog.RefreshAsync(_session.GetActionsAsync, _stop.Token);

    private void RefreshActionCatalog()
    {
        var state = _actionCatalog.GetSnapshot();
        if (ReferenceEquals(state, _shownActionCatalog)) return;
        var catalogChanged = !ReferenceEquals(state.Catalog, _shownActionCatalog?.Catalog);
        _shownActionCatalog = state;
        _loadingActions = state.Loading;
        _refreshActionsButton.IsEnabled = state.Connected && !state.Loading;
        if (catalogChanged)
        {
            var catalog = state.Catalog;
            _actions = catalog.Actions;
            _actionSource = catalog.Source;
            if (catalog.Error is { } error)
                _model.LogAction("ListTriggerableActions", null, null, $"failed; action triggering unavailable: {error}");

            string[] categories = [AllCategories, .. _actions.Select(a => a.Category).Distinct().Order(StringComparer.Ordinal)];
            _categoryBox.Items(categories).SelectedIndex(0);
            _category = AllCategories;
            SelectAction(null);
            ApplyActionFilter();
        }
        _triggerButton.IsEnabled = !_triggering && _selectedAction is { } selected && CanTriggerAction(selected.Name);
        UpdateMappedActionButtons();
    }

    private void Refresh()
    {
        RefreshCapture();
        RefreshActionCatalog();
        var mappedSnapshot = _session.Current;
        if (!ReferenceEquals(mappedSnapshot, _mappedSnapshot))
        {
            _mappedSnapshot = mappedSnapshot;
            _mappedActionsView.Invalidate();
            UpdateMappedActionButtons();
        }
        var dynamicSnapshot = _dynamic.GetSnapshot();
        if (dynamicSnapshot.Version != _shownDynamicVersion)
        {
            _shownDynamicVersion = dynamicSnapshot.Version;
            _dynamicSchema.Text = dynamicSnapshot.Schema;
            _dynamicStatus.Text = $"{dynamicSnapshot.Status}  •  {dynamicSnapshot.FrameCount} frames";
            _dynamicJson.Text = dynamicSnapshot.Json;
        }
        var snapshot = _model.GetSnapshot();
        _retryButton.IsEnabled = !_disconnecting &&
            _session.Current.Status is TelemetryStreamEventKind.Disconnected or TelemetryStreamEventKind.Connecting &&
            !_watchTask.IsCompleted;
        if (_catalogDirty || !ReferenceEquals(snapshot.ProtocolFrame, _catalogSnapshot?.ProtocolFrame))
        {
            _catalogSnapshot = snapshot;
            _catalogDirty = false;
            _catalogRows.Clear();
            _catalogRows.AddRange(FieldCatalogModel.Read(snapshot.ProtocolFrame, _catalogSurface).Where(row =>
                _catalogFilter.Length == 0 || row.Id.Contains(_catalogFilter, StringComparison.OrdinalIgnoreCase) ||
                row.Label.Contains(_catalogFilter, StringComparison.OrdinalIgnoreCase) ||
                row.Value.Contains(_catalogFilter, StringComparison.OrdinalIgnoreCase)));
            _catalogView.Invalidate();
        }
        var age = snapshot.LastFrameAt is { } at ? $"{(DateTimeOffset.UtcNow - at).TotalSeconds:0.0}s ago" : "never";
        var stale = snapshot.StaleSections == TelemetrySections.None ? "" : $"  •  stale: {snapshot.StaleSections}";
        var retry = snapshot.RetryDelay is { } delay ? $"  |  retry delay: {delay.TotalSeconds:0.0}s" : "";
        _status.Text = $"{_address}  •  {snapshot.Status}  •  {snapshot.FrameCount} frames, last {age}  •  " +
                       $"{_actions.Count} actions ({_actionSource}){stale}{retry}  |  life: {snapshot.Life.Sequence} ({snapshot.Life.Last?.ToString() ?? "none"})";
        if (snapshot.Version == _shownVersion) return;
        _shownVersion = snapshot.Version;

        if (!snapshot.Sections.SequenceEqual(_shownSections))
        {
            _shownSections = snapshot.Sections;
            _sectionTree.ItemsSource(
                [new TreeViewNode(AllSections, [], AllSections), .. snapshot.Sections.Select(s => new TreeViewNode(s, [], s))]);
        }

        ApplyFieldFilter(snapshot);
        _logRows.Clear();
        _logRows.AddRange(snapshot.Log);
        _logView.Invalidate();
        if (string.IsNullOrEmpty(_json.Text)) _json.Text = snapshot.Json;
    }

    private void ApplyFieldFilter() => ApplyFieldFilter(_model.GetSnapshot());

    private void ApplyFieldFilter(ModelSnapshot snapshot)
    {
        _fieldRows.Clear();
        _fieldRows.AddRange(snapshot.Fields.Where(r =>
            (_section == AllSections || r.Section == _section) &&
            (_fieldFilter.Length == 0 ||
             r.Path.Contains(_fieldFilter, StringComparison.OrdinalIgnoreCase) ||
             r.Value.Contains(_fieldFilter, StringComparison.OrdinalIgnoreCase))));
        _fieldsView.Invalidate();
    }

    private void ApplyActionFilter()
    {
        _actionRows.Clear();
        _actionRows.AddRange(_actions.Where(a =>
            (_category == AllCategories || a.Category == _category) &&
            (_actionFilter.Length == 0 ||
             a.Name.Contains(_actionFilter, StringComparison.OrdinalIgnoreCase) ||
             a.Category.Contains(_actionFilter, StringComparison.OrdinalIgnoreCase))));
        _actionsView.Invalidate();
    }

    private void SelectAction(GameAction? action)
    {
        _selectedAction = action;
        _selectedText.Text = action?.Name ?? "Select an action.";
        _hold.IsEnabled = action?.Holdable == true;
        _triggerButton.IsEnabled = action is not null && !_triggering && CanTriggerAction(action.Name);
    }

    private async Task TriggerSelectedAsync()
    {
        if (_selectedAction is not { } action || _triggering || _loadingActions ||
            !CanTriggerAction(action.Name)) return;
        TimeSpan? hold = action.Holdable && _hold.Value > 0 ? TimeSpan.FromMilliseconds(_hold.Value) : null;
        _triggering = true;
        _triggerButton.IsEnabled = false;
        UpdateMappedActionButtons();
        try
        {
            var result = await _session.TriggerActionAsync(action.Name, hold, _stop.Token);
            _model.LogAction(action.Name, hold, result);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _model.LogAction(action.Name, hold, null, $"error: {ex.Message}");
        }
        finally
        {
            _triggering = false;
            _triggerButton.IsEnabled = _selectedAction is { } selected && CanTriggerAction(selected.Name);
            UpdateMappedActionButtons();
        }
    }

    private static string FormatAge(FieldRow row)
    {
        var seconds = (DateTimeOffset.UtcNow - row.LastChanged).TotalSeconds;
        return seconds < 2 ? "● now" : seconds < 60 ? $"{seconds:0}s ago" : row.LastChanged.ToLocalTime().ToString("HH:mm:ss");
    }

    private async Task WatchSessionAsync()
    {
        try
        {
            await using var updates = _session.WatchAsync(_stop.Token).GetAsyncEnumerator(_stop.Token);
            if (!await updates.MoveNextAsync().ConfigureAwait(false)) return;
            await _session.StartAsync(_stop.Token).ConfigureAwait(false);
            ApplySessionUpdate(updates.Current);
            while (await updates.MoveNextAsync().ConfigureAwait(false))
            {
                ApplySessionUpdate(updates.Current);
            }
        }
        catch (OperationCanceledException) when (_stop.IsCancellationRequested)
        {
        }
        catch (Exception ex)
        {
            if (_session.Current.Status == TelemetryStreamEventKind.Unauthenticated)
            {
                _authenticationRejected = true;
                _model.Apply(_session.Current);
                _dynamic.StreamStopped("Authentication rejected; change the passphrase.");
            }
            else
            {
                _model.StreamStopped($"Stream stopped: {ex.Message}");
                _dynamic.StreamStopped(ex.Message);
            }
        }
        finally
        {
            _actionCatalog.SetConnection(false);
        }
    }

    private void ApplySessionUpdate(TelemetrySessionUpdate update)
    {
        if (_stop.IsCancellationRequested) return;
        _model.Apply(update);
        _dynamic.Apply(update);
        if (update.Kind == TelemetryStreamEventKind.Unauthenticated) _authenticationRejected = true;
        if (_actionCatalog.SetConnection(update.Snapshot.Status == TelemetryStreamEventKind.Connected))
            _actionCatalog.UseDiscoveredActions(update.Snapshot.Actions);
    }
}
