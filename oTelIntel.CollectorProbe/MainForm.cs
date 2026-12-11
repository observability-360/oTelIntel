using oTelIntel.CollectorProbe.Core;

namespace oTelIntel.CollectorProbe;

/// <summary>
/// Thin UI over <see cref="ProbeSession"/>. All decisions about what counts as emitting
/// live in Core so they can be unit-tested without a form.
/// </summary>
public sealed class MainForm : Form
{
    private const string DefaultEndpoint = "http://localhost:8889/metrics";

    private static readonly Color ActiveColor = Color.FromArgb(198, 239, 206);
    private static readonly Color SeenColor   = Color.FromArgb(255, 235, 156);
    private static readonly Color MutedColor  = Color.FromArgb(240, 240, 240);

    private readonly IMetricsSource _metricsSource;

    private readonly TextBox _endpointBox = new() { Text = DefaultEndpoint, Dock = DockStyle.Fill };
    private readonly NumericUpDown _durationBox = new()
    {
        Minimum = ProbeOptions.MinDurationSeconds, Maximum = ProbeOptions.MaxDurationSeconds, Value = 60, Width = 80
    };
    private readonly NumericUpDown _intervalBox = new()
    {
        Minimum = ProbeOptions.MinIntervalSeconds, Maximum = ProbeOptions.MaxIntervalSeconds, Value = 5, Width = 80
    };
    private readonly Button _startButton  = new() { Text = "Start", AutoSize = true };
    private readonly Button _cancelButton = new() { Text = "Cancel", AutoSize = true, Enabled = false };
    private readonly ProgressBar _progressBar = new() { Dock = DockStyle.Fill };
    private readonly DataGridView _grid = new()
    {
        Dock = DockStyle.Fill,
        ReadOnly = true,
        AllowUserToAddRows = false,
        AllowUserToDeleteRows = false,
        RowHeadersVisible = false,
        AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill,
        SelectionMode = DataGridViewSelectionMode.FullRowSelect
    };
    private readonly Label _coverageLabel = new() { Dock = DockStyle.Fill, AutoSize = true, ForeColor = Color.DarkRed };
    private readonly ToolStripStatusLabel _statusLabel = new() { Text = "Idle", Spring = true, TextAlign = ContentAlignment.MiddleLeft };

    private CancellationTokenSource? _runCts;

    public MainForm(HttpClient httpClient)
    {
        _metricsSource = new HttpMetricsSource(httpClient);

        Text = "oTelIntel Collector Probe — Count Connector";
        MinimumSize = new Size(720, 480);
        Size = new Size(900, 600);
        StartPosition = FormStartPosition.CenterScreen;

        BuildLayout();

        _startButton.Click  += async (_, _) => await StartAsync();
        _cancelButton.Click += (_, _) => _runCts?.Cancel();
        FormClosing         += (_, _) => _runCts?.Cancel();
    }

    private void BuildLayout()
    {
        var inputs = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, ColumnCount = 4, Padding = new Padding(8) };
        inputs.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        inputs.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        inputs.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        inputs.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        inputs.Controls.Add(FieldLabel("Metrics endpoint:"), 0, 0);
        inputs.Controls.Add(_endpointBox, 1, 0);
        inputs.SetColumnSpan(_endpointBox, 3);

        var timing = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = Padding.Empty };
        timing.Controls.Add(FieldLabel("Listen for (s):"));
        timing.Controls.Add(_durationBox);
        timing.Controls.Add(FieldLabel("Poll every (s):"));
        timing.Controls.Add(_intervalBox);
        inputs.Controls.Add(FieldLabel("Window:"), 0, 1);
        inputs.Controls.Add(timing, 1, 1);
        inputs.Controls.Add(_startButton, 2, 1);
        inputs.Controls.Add(_cancelButton, 3, 1);

        inputs.Controls.Add(FieldLabel("Progress:"), 0, 2);
        inputs.Controls.Add(_progressBar, 1, 2);
        inputs.SetColumnSpan(_progressBar, 3);

        inputs.Controls.Add(_coverageLabel, 0, 3);
        inputs.SetColumnSpan(_coverageLabel, 4);

        _grid.Columns.Add("Namespace", "Namespace");
        _grid.Columns.Add("Service", "Service");
        _grid.Columns.Add("Traces", "Traces");
        _grid.Columns.Add("Metrics", "Metrics");
        _grid.Columns.Add("Logs", "Logs");

        var legend = new Label
        {
            Dock = DockStyle.Bottom,
            AutoSize = false,
            Height = 36,
            Padding = new Padding(8, 4, 8, 4),
            Text = "Active = counter increased during the window.  Seen = non-zero counter, but no increase " +
                   "(may predate the window).  — = not seen.  n/a = collector isn't counting this signal."
        };

        var status = new StatusStrip();
        status.Items.Add(_statusLabel);

        Controls.Add(_grid);
        Controls.Add(legend);
        Controls.Add(inputs);
        Controls.Add(status);
    }

    private static Label FieldLabel(string text) =>
        new() { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(3, 7, 3, 3) };

    private async Task StartAsync()
    {
        var options = ProbeOptions.Create(_endpointBox.Text, (int)_durationBox.Value, (int)_intervalBox.Value);
        if (!options.IsSuccess)
        {
            MessageBox.Show(this, options.Error, "Invalid settings", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        SetRunning(true);
        _grid.Rows.Clear();
        _coverageLabel.Text = string.Empty;
        _progressBar.Maximum = options.Value!.PollCount;
        _progressBar.Value = 0;
        _statusLabel.Text = $"Polling {options.Value.Endpoint} …";

        using var cts = new CancellationTokenSource();
        _runCts = cts;
        var session = new ProbeSession(_metricsSource);
        var progress = new Progress<ProbeSnapshot>(Render);

        try
        {
            var final = await session.RunAsync(options.Value, progress, cts.Token);
            _statusLabel.Text = Summarise(final, "Finished");
        }
        catch (OperationCanceledException)
        {
            _statusLabel.Text = "Cancelled — results show polls completed so far.";
        }
        finally
        {
            _runCts = null;
            if (!IsDisposed) SetRunning(false);
        }
    }

    private void Render(ProbeSnapshot snapshot)
    {
        if (IsDisposed) return;

        _progressBar.Value = Math.Min(snapshot.PollsCompleted, _progressBar.Maximum);
        _statusLabel.Text = Summarise(snapshot, "Running");

        var missing = Enum.GetValues<TelemetrySignal>().Where(s => !snapshot.CountedSignals.Contains(s)).ToList();
        _coverageLabel.Text = snapshot.PollsSucceeded > 0 && missing.Count > 0
            ? $"No Count Connector counter found for: {string.Join(", ", missing)} — emission for those signals cannot be determined."
            : string.Empty;

        _grid.SuspendLayout();
        _grid.Rows.Clear();
        foreach (var svc in snapshot.Services)
        {
            var row = _grid.Rows[_grid.Rows.Add(svc.Namespace, svc.ServiceName, "", "", "")];
            row.Cells[0].ToolTipText = svc.Job;
            PaintCell(row.Cells[2], svc.Traces);
            PaintCell(row.Cells[3], svc.Metrics);
            PaintCell(row.Cells[4], svc.Logs);
        }
        _grid.ResumeLayout();
    }

    private static void PaintCell(DataGridViewCell cell, EmissionStatus status)
    {
        (cell.Value, cell.Style.BackColor) = status switch
        {
            EmissionStatus.Active        => ("Active", ActiveColor),
            EmissionStatus.Seen          => ("Seen", SeenColor),
            EmissionStatus.NotSeen       => ("—", Color.Empty),
            EmissionStatus.NotDetermined => ("n/a", MutedColor),
            _                            => ("?", Color.Empty)
        };
    }

    private static string Summarise(ProbeSnapshot s, string state)
    {
        var text = $"{state}: poll {s.PollsCompleted}/{s.PollsPlanned}, {s.PollsSucceeded} succeeded, {s.Services.Count} service(s).";
        return s.LastError is null ? text : $"{text}  Last error: {s.LastError}";
    }

    private void SetRunning(bool running)
    {
        _startButton.Enabled  = !running;
        _cancelButton.Enabled = running;
        _endpointBox.Enabled  = !running;
        _durationBox.Enabled  = !running;
        _intervalBox.Enabled  = !running;
    }
}
