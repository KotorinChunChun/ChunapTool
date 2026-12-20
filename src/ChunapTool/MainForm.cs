using ChunapTool.Core;
using ChunapTool.Native;
using ChunapTool.Operations;
using ChunapTool.Thumbnails;

namespace ChunapTool;

public sealed class MainForm : BrandedForm
{
    private readonly IWindowService windows;
    private readonly bool passive;
    private readonly IWindowTargetPicker targetPicker;
    private IReadOnlyList<WindowEntry> candidates = [];
    internal bool picking;
    private WindowEntry? pickedCandidate;
    private bool previewExpanded;
    // 折りたたみ時の最小サイズはDPI自動拡大の結果をそのまま使い、展開時はこの96DPI基準の差分だけ増減する。
    private const int PreviewMinimumHeight = 420 - 255;
    private const int DefaultPreviewHeight = 294;
    private int? expandedPreviewHeight;
    internal TableLayoutPanel layout = null!;
    internal readonly Button targetPickerButton = new() { Text = "⌖", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, AccessibleName = "対象をドラッグして選択", MinimumSize = new Size(38, 0) };
    internal readonly Button previewToggle = new() { Text = "▼", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, AccessibleName = "プレビューを表示", MinimumSize = new Size(32, 0) };
    private readonly Button thumbnailSelect = new() { Text = "サムネイル選択", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(75, 0), Anchor = AnchorStyles.Left };
    private ThumbnailPickerForm? thumbnailPicker;
    internal readonly WindowHistory history = new();
    internal readonly DwmPreview preview = new();
    private readonly ToolTip tooltip = new() { ShowAlways = true, InitialDelay = 500, ReshowDelay = 100, AutoPopDelay = 10000 };
    private (WindowState? Target, BoundsBasis Basis)? undoPreview;
    internal readonly TextBox search = new() { Dock = DockStyle.Fill, PlaceholderText = "タイトルまたは実行ファイル名", AccessibleName = "検索" };
    internal readonly ComboBox targets = new() { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "対象ウィンドウ", DropDownWidth = 800 };
    internal readonly Button refresh = new() { Text = "更新", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(75, 0) };
    internal readonly CheckBox autoRead = new() { Text = "自動読み取り", Checked = true, AutoSize = true };
    internal readonly CheckBox autoApply = new() { Text = "自動反映", Checked = true, AutoSize = true };
    internal readonly CheckBox allowOutside = new() { Text = "画面外可", AutoSize = true };
    internal readonly CheckBox maximize = new() { Text = "最大化", Appearance = Appearance.Button, AutoSize = true };
    internal readonly CheckBox alwaysOnTop = new() { Text = "最前面", Checked = true, AutoSize = true };
    internal readonly Button apply = new() { Text = "適用", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(75, 0) };
    internal readonly Button undo = new() { Text = "戻す", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(75, 0) };
    internal readonly ComboBox basis = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 80, AccessibleName = "座標の基準" };
    internal readonly CheckBox keepAspect = new() { Text = "比率固定", AutoSize = true };
    internal readonly Button presetButton = new() { Text = "プリセット ▼", AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, MinimumSize = new Size(75, 0) };
    internal readonly ContextMenuStrip presetMenu = new();
    private readonly SettingsStore? settings;
    private readonly bool settingsWritable;
    internal readonly PresetSource presets;
    // 比率固定の元（幅÷高さ）。固定をONにした時点の対象のサイズか、選んだプリセットの比率。
    internal double? aspectRatio;
    private bool syncingAspect;
    internal readonly NumericUpDown[] numbers = Enumerable.Range(0, 4).Select(i => new NumericUpDown
    {
        Minimum = i < 2 ? -1000000 : 32, Maximum = 1000000, Width = 110,
        ThousandsSeparator = false, AccessibleName = new[] { "X座標", "Y座標", "幅", "高さ" }[i]
    }).ToArray();
    internal readonly Panel previewArea = new() { Dock = DockStyle.Fill, BackColor = Color.FromArgb(24, 27, 32), Margin = new Padding(0, 10, 0, 0) };
    internal readonly Label previewMessage = new() { Dock = DockStyle.Fill, ForeColor = Color.Gainsboro, TextAlign = ContentAlignment.MiddleCenter, Text = "対象ウィンドウを選択してください" };
    internal readonly Label status = new() { Dock = DockStyle.Fill, AutoEllipsis = true, TextAlign = ContentAlignment.MiddleLeft };
    internal readonly System.Windows.Forms.Timer poll = new() { Interval = 200 };
    internal readonly System.Windows.Forms.Timer filterDelay = new() { Interval = 250 };
    internal readonly System.Windows.Forms.Timer editDelay = new() { Interval = 250 };
    internal bool reading, busy, dirty;
    private bool geometryEditableWhileBusy;
    private long editRevision;
    internal string? ManagementStopBlockReason => busy || picking || thumbnailPicker is { IsDisposed: false }
        ? "ウィンドウ操作中のため停止できません。" : null;
    internal WindowEntry? selected;
    private WindowState? current;
    private bool previewFailed;
    private (WindowBounds Bounds, WindowBounds WorkArea)? lastConstraintAttempt;

    public MainForm() : this(new NativeWindowService()) { }

    // settingsがnull（不可視UI回帰など）の場合は、設定ファイルを読み書きしない。
    internal MainForm(IWindowService windowService, bool passive = false, IWindowTargetPicker? targetPicker = null, SettingsStore? settings = null)
    {
        windows = windowService;
        this.passive = passive;
        this.targetPicker = targetPicker ?? new WindowTargetPicker();
        this.settings = settings;
        presets = new PresetSource(settings);
        string? settingsWarning = null;
        var saved = new GuiSettings();
        settingsWritable = settings is not null;
        if (settings is not null)
        {
            saved = settings.LoadOrRecover(out settingsWarning, out var writable).Gui;
            settingsWritable = writable;
        }
        // DPIの自動拡大はレイアウト再開時に行われるため、構築全体を一時停止で囲む。
        SuspendLayout();
        Text = WindowTitle.Create();
        Font = new Font("Yu Gothic UI", 10);
        AutoScaleMode = AutoScaleMode.Dpi;
        // 以下のサイズと行・列の幅は96DPI基準。基準DPIを指定しないと自動拡大されず、125%などで文字だけが大きくなる。
        AutoScaleDimensions = new SizeF(96F, 96F);
        ClientSize = new Size(820, CollapsedClientHeight);
        MinimumSize = new Size(780, 295);
        StartPosition = FormStartPosition.CenterScreen;
        if (passive) { Opacity = 0; ShowInTaskbar = false; }
        BuildLayout();
        // 保存した設定は、イベントを登録する前に反映する（読み込みで保存や反映を起こさない）。
        autoRead.Checked = saved.AutoRead;
        autoApply.Checked = saved.AutoApply;
        allowOutside.Checked = saved.AllowOutside;
        alwaysOnTop.Checked = saved.ToolTopMost;
        basis.SelectedIndex = saved.Basis == BoundsBasis.Client ? 1 : 0;
        keepAspect.Checked = saved.KeepAspect;
        TopMost = !passive && saved.ToolTopMost;
        ResumeLayout(false);
        PerformLayout();
        ConfigureTooltips();
        autoRead.CheckedChanged += (_, _) => SaveGui(gui => gui with { AutoRead = autoRead.Checked });
        autoApply.CheckedChanged += (_, _) => SaveGui(gui => gui with { AutoApply = autoApply.Checked });
        allowOutside.CheckedChanged += (_, _) => SaveGui(gui => gui with { AllowOutside = allowOutside.Checked });
        alwaysOnTop.CheckedChanged += (_, _) => SaveGui(gui => gui with { ToolTopMost = alwaysOnTop.Checked });
        basis.SelectedIndexChanged += (_, _) => { ChangeBasis(); SaveGui(gui => gui with { Basis = CurrentBasis }); };
        keepAspect.CheckedChanged += (_, _) =>
        {
            aspectRatio = keepAspect.Checked ? CurrentAspect() : null;
            SaveGui(gui => gui with { KeepAspect = keepAspect.Checked });
        };
        presetButton.Click += (_, _) => presetMenu.Show(presetButton, new Point(0, presetButton.Height));
        presetMenu.Opening += (_, e) =>
        {
            BuildPresetMenu();
            // 初回は項目が空のため、WinForms が設定したキャンセル判定を構築後に更新する。
            e.Cancel = presetMenu.Items.Count == 0;
        };
        search.TextChanged += (_, _) => ApplyTargetFilter();
        filterDelay.Tick += (_, _) => { filterDelay.Stop(); RefreshTargets(); };
        refresh.Click += (_, _) => RefreshTargets();
        previewToggle.Click += (_, _) => TogglePreview();
        thumbnailSelect.Click += (_, _) => OpenThumbnailPicker();
        targetPickerButton.MouseDown += (_, e) => { if (e.Button == MouseButtons.Left) BeginTargetPick(); };
        targetPickerButton.MouseMove += (_, _) => { if (picking) UpdateTargetPick(Cursor.Position); };
        targetPickerButton.MouseUp += (_, e) =>
        {
            if (!picking || e.Button != MouseButtons.Left) return;
            UpdateTargetPick(Cursor.Position);
            EndTargetPick(true);
        };
        targetPickerButton.MouseCaptureChanged += (_, _) =>
        {
            if (picking && !targetPickerButton.Capture) EndTargetPick(false);
        };
        targets.SelectedIndexChanged += (_, _) => { if (!reading) SelectTarget(); };
        alwaysOnTop.CheckedChanged += (_, _) => TopMost = alwaysOnTop.Checked;
        autoRead.CheckedChanged += (_, _) => RefreshState(false);
        autoApply.CheckedChanged += (_, _) =>
        {
            editDelay.Stop();
            if (autoApply.Checked && dirty) editDelay.Start();
            UpdateControls();
        };
        allowOutside.CheckedChanged += async (_, _) =>
        {
            if (reading) return;
            lastConstraintAttempt = null;
            if (autoApply.Checked) await ApplyAsync();
        };
        maximize.CheckedChanged += async (_, _) => { if (!reading) await MaximizeAsync(); };
        apply.Click += async (_, _) => await ApplyAsync();
        undo.Click += async (_, _) => await UndoAsync();
        undo.KeyDown += (_, e) =>
        {
            if (e.KeyCode != Keys.F1) return;
            e.SuppressKeyPress = true;
            if (!passive && undo.AccessibleDescription is { } text) tooltip.Show(text, undo, 0, undo.Height, tooltip.AutoPopDelay);
        };
        undo.Leave += (_, _) => tooltip.Hide(undo);
        foreach (var number in numbers)
        {
            number.ValueChanged += (_, _) =>
            {
                if (reading || (busy && !geometryEditableWhileBusy)) return;
                dirty = true;
                editRevision++;
                SyncAspect(number);
                if (autoApply.Checked && !busy) { editDelay.Stop(); editDelay.Start(); }
            };
            number.TextChanged += (_, _) =>
            {
                // 安定確認中に次の欄へ入力した未確定の文字列も上書きしない。
                if (reading || !busy || !geometryEditableWhileBusy) return;
                dirty = true;
                editRevision++;
            };
            number.KeyDown += async (_, e) =>
            {
                if (e.KeyCode != Keys.Enter) return;
                e.SuppressKeyPress = true;
                ValidateChildren();
                if (autoApply.Checked) await ApplyAsync();
            };
        }
        editDelay.Tick += async (_, _) => { editDelay.Stop(); if (autoApply.Checked) await ApplyAsync(); };
        poll.Tick += (_, _) => RefreshState(false);
        previewArea.Resize += (_, _) => UpdatePreview();
        Resize += (_, _) => UpdatePreview();
        Shown += (_, _) =>
        {
            if (saved.PreviewExpanded) TogglePreview();
            RefreshTargets();
            poll.Start();
            if (settingsWarning is not null) SetStatus(settingsWarning, true);
        };
        FormClosed += (_, _) => { poll.Stop(); filterDelay.Stop(); editDelay.Stop(); preview.Dispose(); };
        UpdateControls();
        SetStatus("対象を選ぶと、位置・サイズを調整できます。");
    }

    private const int CollapsedClientHeight = 256;
    internal const int PreviewRow = 5;

    internal BoundsBasis CurrentBasis => basis.SelectedIndex == 1 ? BoundsBasis.Client : BoundsBasis.Frame;

    // 設定は項目ごとに、ファイルを読み直してから保存する。CLIで変えた他の項目を上書きしない。
    private void SaveGui(Func<GuiSettings, GuiSettings> change)
    {
        if (settings is null || !settingsWritable) return;
        try { settings.Update(document => document.Gui = change(document.Gui)); }
        catch (Exception ex) when (ex is SettingsException or IOException or UnauthorizedAccessException)
        {
            SetStatus($"設定を保存できません: {ex.Message}", true);
        }
    }

    // 基準を切り替えても、未適用の入力値は同じ見える枠を指すよう換算して保つ。
    private void ChangeBasis()
    {
        if (current is null) return;
        var previous = CurrentBasis == BoundsBasis.Client ? BoundsBasis.Frame : BoundsBasis.Client;
        if (dirty)
        {
            var frame = BoundsBases.ToFrame(InputBounds(), current, previous);
            WriteBounds(BoundsBases.FromFrame(frame, current, CurrentBasis));
        }
        else WriteState(current);
        if (keepAspect.Checked) aspectRatio = CurrentAspect();
        UpdateUndoTooltip();
    }

    private double CurrentAspect()
    {
        var size = current is null ? InputBounds() : BoundsBases.Read(current, CurrentBasis);
        return AspectRatio.Of(size.Width, size.Height);
    }

    // 比率固定中は、幅を編集すると高さを、高さを編集すると幅を更新する。
    private void SyncAspect(NumericUpDown edited)
    {
        if (syncingAspect || !keepAspect.Checked || aspectRatio is not { } ratio) return;
        int index = Array.IndexOf(numbers, edited);
        if (index < 2) return;
        var (width, height) = index == 2
            ? AspectRatio.Fit((int)numbers[2].Value, null, ratio, (int)numbers[2].Value)
            : AspectRatio.Fit(null, (int)numbers[3].Value, ratio, (int)numbers[2].Value);
        syncingAspect = true;
        try
        {
            var other = numbers[index == 2 ? 3 : 2];
            other.Value = Math.Clamp(index == 2 ? height : width, other.Minimum, other.Maximum);
        }
        finally { syncingAspect = false; }
    }

    internal void BuildPresetMenu()
    {
        presetMenu.Items.Clear();
        try
        {
            var items = presets.Load();
            var load = autoApply.Checked || items.Count == 0 ? null : new ToolStripMenuItem("入力欄に読み込む");
            foreach (var preset in items)
            {
                presetMenu.Items.Add(preset.ToString(), null, async (_, _) => await ApplyPresetAsync(preset));
                load?.DropDownItems.Add(preset.ToString(), null, (_, _) => LoadPresetInputs(preset));
            }
            if (presetMenu.Items.Count == 0) presetMenu.Items.Add(new ToolStripMenuItem("（プリセットはありません）") { Enabled = false });
            else if (load is not null)
            {
                presetMenu.Items.Add(new ToolStripSeparator());
                presetMenu.Items.Add(load);
            }
        }
        catch (Exception ex) when (ex is SettingsException or IOException or UnauthorizedAccessException)
        {
            presetMenu.Items.Add(new ToolStripMenuItem("（プリセットを読めません）") { Enabled = false });
            SetStatus($"プリセットを読めません: {ex.Message}", true);
        }
        presetMenu.Items.Add(new ToolStripSeparator());
        presetMenu.Items.Add("プリセットの管理…", null, (_, _) => OpenPresetEditor());
    }

    internal void LoadPresetInputs(Preset preset)
    {
        if (autoApply.Checked || !presetButton.Enabled || current is null) return;
        if ((preset.Basis == BoundsBasis.Client || CurrentBasis == BoundsBasis.Client) && current.ClientBounds is null)
        {
            SetStatus("中身のサイズを取得できないため、読み込めません。", true);
            return;
        }
        var frame = BoundsBases.ToFrame(new WindowBounds(0, 0, preset.Width, preset.Height), current, preset.Basis);
        var size = BoundsBases.FromFrame(frame, current, CurrentBasis);
        if (size.Width < numbers[2].Minimum || size.Height < numbers[3].Minimum ||
            size.Width > numbers[2].Maximum || size.Height > numbers[3].Maximum)
        {
            SetStatus("換算後のサイズが入力範囲外です。基準をプリセットに合わせてください。", true);
            return;
        }
        WriteBounds(InputBounds() with { Width = size.Width, Height = size.Height });
        if (keepAspect.Checked) aspectRatio = AspectRatio.Of(size.Width, size.Height);
        dirty = true;
        editRevision++;
        SetStatus($"「{preset.Name}」を入力欄に読み込みました。未適用です。");
    }

    // プリセットは位置を変えず、プリセットの基準で幅・高さだけを変える。比率固定中はプリセットの比率に切り替える。
    internal async Task ApplyPresetAsync(Preset preset)
    {
        editDelay.Stop();
        if (busy || selected is null || current is null || current.IsMaximized || current.IsMinimized) return;
        if (keepAspect.Checked) aspectRatio = AspectRatio.Of(preset.Width, preset.Height);
        await ApplyRequestAsync(new BoundsRequest(null, null, preset.Width, preset.Height) { Basis = preset.Basis },
            $"プリセット「{preset.Name}」を反映しました。");
    }

    private void OpenPresetEditor()
    {
        var size = InputBounds();
        using var editor = new PresetEditorForm(presets, new Size(size.Width, size.Height), CurrentBasis, passive);
        editor.ShowDialog(this);
    }

    private void ConfigureTooltips()
    {
        tooltip.SetToolTip(refresh, "対象ウィンドウの候補一覧を再取得します。");
        tooltip.SetToolTip(targetPickerButton, "左ボタンを押したまま対象ウィンドウへドラッグし、離して選択します。\nEscで取り消します。");
        tooltip.SetToolTip(thumbnailSelect, "ウィンドウの撮影画像から操作対象を選びます。\n選択画面を閉じると撮影を停止します。");
        tooltip.SetToolTip(autoRead, "対象の位置・サイズの変化を入力欄へ読み取ります。\n編集中・未適用の値は保持します。");
        tooltip.SetToolTip(autoApply, "位置・サイズの編集を自動で反映します。\nOFFでは「適用」を押すまで反映しません。");
        tooltip.SetToolTip(allowOutside, "モニターの作業領域外への移動・サイズ指定を許可します。\nOFFでは反映時に作業領域（タスクバーを除く）へ収めます。");
        tooltip.SetToolTip(alwaysOnTop, "ChunapToolを他のウィンドウより手前に表示します。");
        tooltip.SetToolTip(apply, "入力した位置・サイズを対象へ反映します。\n「自動反映」がOFFのときに使用できます。");
        UpdateUndoTooltip();
        tooltip.SetToolTip(basis, "X/Y/W/Hの基準を選びます。\n枠: 見えるウィンドウ枠 / 中身: タイトルバーと枠を除いたクライアント領域");
        tooltip.SetToolTip(keepAspect, "幅か高さを編集すると、縦横比を保つようにもう一方を更新します。\n比率は固定をONにした時点のサイズか、選んだプリセットの比率です。");
        tooltip.SetToolTip(presetButton, "プリセットを選ぶとすぐにサイズを反映します。\n自動反映OFFでは「入力欄に読み込む」で適用前に編集できます。\n「プリセットの管理…」で追加・変更・並べ替えができます。");
        UpdateMaximizeTooltip(false);
        UpdatePreviewTooltip();
    }

    private void UpdateUndoTooltip()
    {
        const string help = "最大100手。対象を切り替えると履歴をリセットします。";
        history.TryPeekUndo(out var target);
        if (undoPreview == (target, CurrentBasis)) return;
        undoPreview = (target, CurrentBasis);
        string text = "対象の位置・サイズ・最大化状態を一つ前へ戻します。\n" + help;
        if (target is not null)
        {
            var client = CurrentBasis == BoundsBasis.Client && target.ClientBounds is not null;
            var bounds = BoundsBases.Read(target, CurrentBasis);
            var mode = target.IsMaximized ? "最大化" : "通常表示";
            text = $"次の復元先（{mode}・{(client ? "中身" : "枠")}）\n" +
                $"X {bounds.X}　Y {bounds.Y}　幅 {bounds.Width}　高さ {bounds.Height} px\n" + help;
        }
        if (undo.Focused && !passive) tooltip.Hide(undo);
        undo.AccessibleDescription = text;
        tooltip.SetToolTip(undo, text);
    }

    private void UpdateMaximizeTooltip(bool isMaximized)
    {
        var text = isMaximized
            ? "対象ウィンドウを通常表示に戻します。"
            : "対象ウィンドウを最大化します。";
        if (tooltip.GetToolTip(maximize) != text) tooltip.SetToolTip(maximize, text);
    }

    private void UpdatePreviewTooltip() => tooltip.SetToolTip(previewToggle, previewExpanded
        ? "プレビューを折りたたみ、プレビュー処理を停止します。"
        : "対象ウィンドウのプレビューを展開します。");

    private void BuildLayout()
    {
        layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(12), ColumnCount = 1, RowCount = 7 };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 42));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 0));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34));
        var searchRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4 };
        searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 52));
        searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 148));
        searchRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 88));
        alwaysOnTop.Anchor = AnchorStyles.Left;
        searchRow.Controls.Add(Caption("検索"), 0, 0); searchRow.Controls.Add(search, 1, 0);
        searchRow.Controls.Add(thumbnailSelect, 2, 0); searchRow.Controls.Add(alwaysOnTop, 3, 0);
        var targetRow = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4 };
        targetRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 52));
        targetRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        targetRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 48));
        targetRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 88));
        targetPickerButton.Anchor = AnchorStyles.Left;
        targetRow.Controls.Add(Caption("対象"), 0, 0); targetRow.Controls.Add(targets, 1, 0);
        targetRow.Controls.Add(targetPickerButton, 2, 0); targetRow.Controls.Add(refresh, 3, 0);
        var options = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 6, RowCount = 1 };
        options.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        Control[] actions = [maximize, autoRead, autoApply, apply, allowOutside, undo];
        for (var i = 0; i < actions.Length; i++)
        {
            options.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            actions[i].Anchor = AnchorStyles.Left;
            options.Controls.Add(actions[i], i, 0);
        }
        var geometry = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 9, RowCount = 1 };
        geometry.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        geometry.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 40));
        previewToggle.Anchor = AnchorStyles.Left;
        geometry.Controls.Add(previewToggle, 0, 0);
        for (var i = 0; i < 4; i++)
        {
            geometry.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 28));
            geometry.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 25));
            geometry.Controls.Add(Caption(new[] { "X", "Y", "W", "H" }[i]), i * 2 + 1, 0);
            numbers[i].Anchor = AnchorStyles.Left | AnchorStyles.Right;
            geometry.Controls.Add(numbers[i], i * 2 + 2, 0);
        }
        // 録画前のサイズ合わせ: 座標の基準、比率固定、プリセット。
        var sizing = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 4, RowCount = 1 };
        sizing.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        basis.Items.AddRange(["枠", "中身"]);
        Control[] sizingControls = [Caption("基準"), basis, keepAspect, presetButton];
        for (var i = 0; i < sizingControls.Length; i++)
        {
            sizing.ColumnStyles.Add(i == 0 ? new ColumnStyle(SizeType.Absolute, 52) : new ColumnStyle(SizeType.AutoSize));
            sizingControls[i].Anchor = AnchorStyles.Left;
            sizing.Controls.Add(sizingControls[i], i, 0);
        }
        previewArea.Controls.Add(previewMessage);
        previewArea.Visible = false;
        layout.Controls.Add(searchRow, 0, 0); layout.Controls.Add(targetRow, 0, 1);
        layout.Controls.Add(options, 0, 2); layout.Controls.Add(geometry, 0, 3);
        layout.Controls.Add(sizing, 0, PreviewRow - 1);
        layout.Controls.Add(previewArea, 0, PreviewRow); layout.Controls.Add(status, 0, PreviewRow + 1);
        Controls.Add(layout);
    }

    private static Label Caption(string text) => new() { Text = text, Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleLeft };

    internal void RefreshTargets()
    {
        if (busy) { filterDelay.Start(); return; }
        try
        {
            candidates = windows.Enumerate("");
            if (selected is not null)
                selected = candidates.FirstOrDefault(entry => entry.Identity == selected.Identity) ?? selected;
            ApplyTargetFilter();
            RefreshState(false);
        }
        catch (Exception ex) { SetStatus($"一覧を取得できません: {ex.Message}", true); }
    }

    private void ApplyTargetFilter()
    {
        var entries = candidates.Where(entry => WindowCandidates.Matches(entry, search.Text)).ToList();
        var count = entries.Count;
        // 絞込外でも現在対象はコンボに保持し、検索だけで別ウィンドウを操作しない。
        if (selected is not null && !entries.Any(entry => entry.Identity == selected.Identity)) entries.Insert(0, selected);
        reading = true;
        try
        {
            targets.BeginUpdate();
            targets.Items.Clear();
            targets.Items.AddRange(entries.Cast<object>().ToArray());
            targets.SelectedIndex = entries.FindIndex(entry => entry.Identity == selected?.Identity);
        }
        finally { targets.EndUpdate(); reading = false; }
        if (!picking) SetStatus(selected is null ? $"{count}件。対象を選択してください。" : $"候補 {count}件 / 対象: {selected.Title}");
    }

    private void SelectTarget()
    {
        try { SelectTargetCore(); }
        catch (Exception ex) { ClearTarget($"対象を読み込めません: {ex.Message}"); }
    }

    private void SelectTargetCore()
    {
        var next = targets.SelectedItem as WindowEntry;
        if (next is null) return;
        ChooseTarget(next);
    }

    private void ChooseTarget(WindowEntry next)
    {
        var state = windows.GetState(next.Identity);
        if (state is null) { ApplyTargetFilter(); SetStatus("対象が終了しました。一覧を更新してください。", true); return; }
        if (next?.Identity == selected?.Identity && next is not null) { selected = next; RefreshState(false); return; }
        editDelay.Stop();
        dirty = false;
        lastConstraintAttempt = null;
        selected = next;
        current = state;
        history.Select(current);
        preview.Clear();
        previewFailed = false;
        if (current is null) { ClearTarget("対象ウィンドウを選択してください"); return; }
        ApplyTargetFilter();
        WriteState(current);
        // 比率固定中に対象を切り替えた場合は、新しい対象のサイズを比率の元にする。
        if (keepAspect.Checked) aspectRatio = CurrentAspect();
        UpdateControls();
        UpdatePreview();
    }

    internal void RefreshState(bool force)
    {
        if (busy || picking || thumbnailPicker is { IsDisposed: false } || selected is null) return;
        try
        {
            var state = windows.GetState(selected.Identity);
            if (state is null) { ClearTarget("対象が終了しました。一覧を更新してください。"); return; }
            var dragging = windows.IsLeftButtonDown;
            current = state;
            if (autoApply.Checked && !state.IsMaximized && !state.IsMinimized && !allowOutside.Checked && !dragging && !dirty)
            {
                var workArea = windows.GetWorkArea(state.Target);
                if (lastConstraintAttempt is { } attempted && attempted != (state.Bounds, workArea))
                    lastConstraintAttempt = null;
                var bounded = WindowGeometry.Constrain(state.Bounds, workArea, false);
                if (bounded != state.Bounds && lastConstraintAttempt != (state.Bounds, workArea))
                {
                    lastConstraintAttempt = (state.Bounds, workArea);
                    _ = ApplyBoundsAsync(state.Bounds, autoConstrain: true);
                    return;
                }
            }
            history.Observe(state, dragging);
            if (force || (autoRead.Checked && !dirty && !numbers.Any(x => x.ContainsFocus))) WriteState(state);
            else WriteMaximized(state);
            UpdateControls();
            UpdatePreview();
        }
        catch (Exception ex) { SetStatus($"状態を取得できません: {ex.Message}", true); }
    }

    private void WriteState(WindowState state)
    {
        WriteBounds(BoundsBases.Read(state, CurrentBasis));
        WriteMaximized(state);
    }

    private WindowBounds InputBounds() =>
        new((int)numbers[0].Value, (int)numbers[1].Value, (int)numbers[2].Value, (int)numbers[3].Value);

    private void WriteBounds(WindowBounds bounds)
    {
        var restore = reading;
        reading = true;
        try
        {
            var values = new[] { bounds.X, bounds.Y, bounds.Width, bounds.Height };
            for (var i = 0; i < 4; i++) numbers[i].Value = Math.Clamp(values[i], numbers[i].Minimum, numbers[i].Maximum);
        }
        finally { reading = restore; }
    }

    private void WriteMaximized(WindowState state) => WriteMaximized(state.IsMaximized);

    // ボタンの状態・表示名・ツールチップをまとめて切り替える。読み取り中として扱い、最大化の要求を起こさない。
    private void WriteMaximized(bool isMaximized)
    {
        var restore = reading;
        reading = true;
        try
        {
            maximize.Checked = isMaximized;
            maximize.Text = isMaximized ? "通常化" : "最大化";
            UpdateMaximizeTooltip(isMaximized);
        }
        finally { reading = restore; }
    }

    internal async Task ApplyAsync()
    {
        editDelay.Stop();
        if (busy || selected is null || current is null || current.IsMaximized || current.IsMinimized) return;
        ValidateChildren();
        var bounds = InputBounds();
        // 入力欄は選んだ基準の値。比率固定中は、作業領域へ収めるために縮める場合も比率を保つ。
        await ApplyRequestAsync(new BoundsRequest(bounds.X, bounds.Y, bounds.Width, bounds.Height)
        {
            Basis = CurrentBasis, Aspect = keepAspect.Checked ? aspectRatio : null,
        });
    }

    private Task ApplyBoundsAsync(WindowBounds frame, bool autoConstrain) =>
        ApplyRequestAsync(new BoundsRequest(frame.X, frame.Y, frame.Width, frame.Height), autoConstrain: autoConstrain);

    private async Task ApplyRequestAsync(BoundsRequest request, string message = "位置・サイズを反映しました。", bool autoConstrain = false)
    {
        WindowBounds requested = default;
        BoundsPlan? plan = null;
        await MutateAsync(actual => BoundsStatus(message, request.Basis, requested, plan!, actual), before =>
        {
            requested = request.Resolve(BoundsBases.Read(before, request.Basis));
            plan = WindowOperations.Plan(before, request, windows.GetWorkArea(before.Target), allowOutside.Checked);
            var desired = plan.Frame;
            windows.ApplyBounds(before.Target, desired);
            return state => WindowOperations.BoundsCompleted(state, before, desired);
        }, observeBefore: !autoConstrain, readGeometry: !autoConstrain || autoRead.Checked, keepGeometryEditable: true);
    }

    private static string BoundsStatus(string success, BoundsBasis basis, WindowBounds requested, BoundsPlan plan, WindowState actual)
    {
        if (basis == BoundsBasis.Client && actual.ClientBounds is null)
            return "反映後の中身の位置・サイズを確認できません。";

        var result = BoundsBases.Read(actual, basis);
        if (requested == result && plan.InBasis == result) return success;

        var changes = new List<string>();
        void Compare(string field, int input, int planned, int measured)
        {
            if (input == planned && planned == measured) return;
            var intermediate = input != planned && planned != measured ? $" → {planned}" : "";
            changes.Add($"{field} {input}{intermediate} → {measured}px");
        }
        Compare("X", requested.X, plan.InBasis.X, result.X);
        Compare("Y", requested.Y, plan.InBasis.Y, result.Y);
        Compare("幅", requested.Width, plan.InBasis.Width, result.Width);
        Compare("高さ", requested.Height, plan.InBasis.Height, result.Height);
        var reason = string.Join("", plan.Warnings);
        if (plan.InBasis != result) reason += "反映後の値が指定と異なります。";
        return $"{(basis == BoundsBasis.Client ? "中身" : "枠")} {string.Join("、", changes)}。{reason}";
    }

    private async Task MaximizeAsync()
    {
        var desired = maximize.Checked;
        await MutateAsync(_ => desired ? "最大化しました。" : "通常の位置・サイズに戻しました。", before =>
        {
            windows.SetMaximized(before.Target, desired);
            return state => WindowOperations.MaximizeCompleted(state, desired);
        });
    }

    internal async Task UndoAsync()
    {
        await MutateAsync(_ => "直前の状態に戻しました。", before =>
        {
            history.Observe(before);
            if (!history.TryPeekUndo(out var target) || target is null)
                throw new InvalidOperationException("戻せる履歴がありません。");
            windows.Restore(target);
            return state => WindowOperations.RestoreCompleted(state, target);
        }, isUndo: true);
    }

    private async Task MutateAsync(Func<WindowState, string> message, Func<WindowState, Func<WindowState, bool>> begin, bool isUndo = false, bool observeBefore = true, bool readGeometry = true, bool keepGeometryEditable = false)
    {
        if (busy || selected is null) return;
        editDelay.Stop();
        busy = true;
        geometryEditableWhileBusy = keepGeometryEditable;
        var revision = editRevision;
        UpdateControls();
        try
        {
            var before = windows.GetState(selected.Identity) ?? throw new InvalidOperationException("対象が終了しました。");
            if (!isUndo && observeBefore) history.Observe(before);
            var completed = begin(before);
            var actual = await WindowOperations.WaitForAsync(windows, before.Target, completed,
                TimeSpan.FromMilliseconds(1800), () => IsDisposed);
            if (isUndo) history.AcceptUndo(actual); else history.Observe(actual);
            current = actual;
            var hasPendingEdits = editRevision != revision;
            if (!hasPendingEdits) dirty = false;
            if (readGeometry && !hasPendingEdits) WriteState(actual); else WriteMaximized(actual);
            SetStatus(message(actual));
        }
        // 待機中に画面を閉じた場合は、破棄した画面へ結果を書かない。
        catch (OperationCanceledException) when (IsDisposed) { }
        catch (Exception ex)
        {
            SetStatus($"変更できません: {ex.Message}", true);
            if (current is not null) WriteMaximized(current);
        }
        finally
        {
            busy = false;
            geometryEditableWhileBusy = false;
            if (!IsDisposed)
            {
                UpdateControls();
                UpdatePreview();
                if (editRevision != revision && dirty && autoApply.Checked) editDelay.Start();
            }
        }
    }

    private void UpdateControls()
    {
        var exists = current is not null;
        var available = !busy && !picking && thumbnailPicker is null;
        var editable = exists && available && !current!.IsMaximized && !current.IsMinimized;
        // 座標反映だけでは入力欄を無効化しない。Tab移動とEnter後のフォーカスを維持する。
        var geometryEditable = exists && (!busy || geometryEditableWhileBusy) && !picking && thumbnailPicker is null
            && !current!.IsMaximized && !current.IsMinimized;
        foreach (var number in numbers) number.Enabled = geometryEditable;
        apply.Enabled = editable && !autoApply.Checked;
        undo.Enabled = exists && available && history.Count > 0;
        undo.Text = history.Count == 0 ? "戻す" : $"戻す ({history.Count})";
        UpdateUndoTooltip();
        maximize.Enabled = exists && available && !current!.IsMinimized && (current.CanMaximize || current.IsMaximized);
        autoRead.Enabled = exists && available;
        autoApply.Enabled = exists && available;
        allowOutside.Enabled = exists && available;
        // 基準と比率固定は対象がなくても選べる（保存した設定として次の対象に使う）。
        basis.Enabled = available;
        keepAspect.Enabled = available;
        presetButton.Enabled = editable;
        targets.Enabled = available;
        refresh.Enabled = available;
        search.Enabled = available;
        targetPickerButton.Enabled = !busy && thumbnailPicker is null;
        thumbnailSelect.Enabled = available;
    }

    private void UpdatePreview()
    {
        if (!IsHandleCreated || IsDisposed) return;
        if (!previewExpanded) { preview.Clear(); return; }
        if (current is not null && !preview.IsAttached && !previewFailed)
        {
            try { preview.Attach(Handle, current.Target.Handle); }
            catch (Exception ex) { previewFailed = true; SetStatus($"プレビューを開始できません: {ex.Message}", true); }
        }
        var visible = current is not null && !current.IsMinimized && WindowState != FormWindowState.Minimized && !previewFailed;
        previewMessage.Text = current is null ? "対象ウィンドウを選択してください"
            : current.IsMinimized ? "対象は最小化されています。復元するとプレビューを再開します。"
            : previewFailed ? "このウィンドウのプレビューを取得できません。" : "";
        if (!preview.IsAttached) return;
        try
        {
            var area = RectangleToClient(previewArea.RectangleToScreen(previewArea.ClientRectangle));
            preview.Update(area, visible);
        }
        catch (Exception ex) { preview.Clear(); previewFailed = true; previewMessage.Text = "プレビューを表示できません。"; SetStatus(ex.Message, true); }
    }

    private void ClearTarget(string message)
    {
        selected = null; current = null; dirty = false;
        history.Select(null);
        preview.Clear();
        reading = true;
        try { targets.SelectedIndex = -1; }
        finally { reading = false; }
        WriteMaximized(false);
        UpdateControls(); UpdatePreview(); SetStatus(message);
    }

    private void SetStatus(string message, bool error = false)
    {
        status.Text = message;
        status.ForeColor = error ? Color.Firebrick : SystemColors.ControlText;
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing) { EndTargetPick(false); thumbnailPicker?.Dispose(); poll.Dispose(); filterDelay.Dispose(); editDelay.Dispose(); preview.Dispose(); tooltip.Dispose(); presetMenu.Dispose(); }
        base.Dispose(disposing);
    }

    // 自動回帰テストでは入力フォーカスや他の開発画面を奪わない。
    protected override bool ShowWithoutActivation => passive;

    protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
    {
        if (picking && keyData == Keys.Escape) { EndTargetPick(false); return true; }
        return base.ProcessCmdKey(ref msg, keyData);
    }

    internal void BeginTargetPick()
    {
        if (busy || picking) return;
        picking = true;
        pickedCandidate = null;
        editDelay.Stop();
        UpdateControls();
        if (!passive) { targetPickerButton.Capture = true; Cursor = Cursors.Cross; }
        SetStatus("対象ウィンドウへドラッグして離してください。Escで取り消します。");
    }

    internal void UpdateTargetPick(Point screenPoint)
    {
        if (!picking) return;
        try { pickedCandidate = targetPicker.Resolve(screenPoint); }
        catch (Exception ex) { pickedCandidate = null; SetStatus(ex.Message, true); return; }
        SetStatus(pickedCandidate is null ? "選択できるウィンドウへドラッグしてください。Escで取消。" : $"選択候補: {pickedCandidate.Title}");
    }

    internal void EndTargetPick(bool accept)
    {
        if (!picking) return;
        var entry = pickedCandidate;
        picking = false;
        pickedCandidate = null;
        if (!passive) { targetPickerButton.Capture = false; Cursor = Cursors.Default; }
        if (accept && entry is not null)
        {
            try { ChooseTarget(entry); }
            catch (Exception ex) { SetStatus($"対象を選択できません: {ex.Message}", true); }
        }
        else SetStatus("対象選択を取り消しました。");
        UpdateControls();
        if (dirty && autoApply.Checked && !IsDisposed) editDelay.Start();
    }

    private void TogglePreview()
    {
        var previousHeight = Height;
        previewExpanded = !previewExpanded;
        SuspendLayout();
        try
        {
            if (!previewExpanded)
            {
                expandedPreviewHeight = Math.Max(150 * DeviceDpi / 96, layout.GetRowHeights()[PreviewRow]);
                preview.Clear();
                previewArea.Visible = false;
                layout.RowStyles[PreviewRow].SizeType = SizeType.Absolute;
                layout.RowStyles[PreviewRow].Height = 0;
                MinimumSize = new Size(MinimumSize.Width, MinimumSize.Height - PreviewMinimumHeight * DeviceDpi / 96);
                if (WindowState == FormWindowState.Normal) ClientSize = new Size(ClientSize.Width, Math.Max(CollapsedClientHeight * DeviceDpi / 96, ClientSize.Height - expandedPreviewHeight.Value));
            }
            else
            {
                MinimumSize = new Size(MinimumSize.Width, MinimumSize.Height + PreviewMinimumHeight * DeviceDpi / 96);
                if (WindowState == FormWindowState.Normal)
                {
                    var area = Screen.FromControl(this).WorkingArea;
                    Height = Math.Min(area.Height, Math.Max(MinimumSize.Height,
                        previousHeight + (expandedPreviewHeight ?? DefaultPreviewHeight * DeviceDpi / 96)));
                    if (Bottom > area.Bottom) Top = Math.Max(area.Top, area.Bottom - Height);
                }
                layout.RowStyles[PreviewRow].SizeType = SizeType.Percent;
                layout.RowStyles[PreviewRow].Height = 100;
                previewArea.Visible = true;
                previewFailed = false;
            }
            previewToggle.Text = previewExpanded ? "▲" : "▼";
            previewToggle.AccessibleName = previewExpanded ? "プレビューを非表示" : "プレビューを表示";
            UpdatePreviewTooltip();
        }
        finally { ResumeLayout(true); }
        UpdatePreview();
        SaveGui(gui => gui with { PreviewExpanded = previewExpanded });
    }

    private void OpenThumbnailPicker()
    {
        if (busy || picking || thumbnailPicker is not null) return;
        editDelay.Stop();
        try
        {
            using var picker = new ThumbnailPickerForm(windows, new WgcThumbnailCapture(), selected?.Identity, search.Text, passive);
            thumbnailPicker = picker;
            UpdateControls();
            picker.Bounds = Screen.FromControl(this).WorkingArea;
            picker.WindowState = FormWindowState.Maximized;
            if (picker.ShowDialog(this) == DialogResult.OK && picker.SelectedEntry is { } entry) ChooseTarget(entry);
        }
        catch (Exception ex) { SetStatus($"サムネイル一覧を開けません: {ex.Message}", true); }
        finally
        {
            thumbnailPicker = null;
            if (!IsDisposed)
            {
                UpdateControls();
                RefreshState(false);
                if (dirty && autoApply.Checked) editDelay.Start();
            }
        }
    }
}
