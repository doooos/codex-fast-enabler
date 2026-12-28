using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace CodexFastEnabler
{
    public sealed class MainForm : Form
    {
        private ComboBox cmbDetected;
        private TextBox txtSourcePath;
        private Button btnRefresh;
        private Button btnBrowseFolder;
        private Button btnBrowseExe;

        private RadioButton radCopyMode;
        private RadioButton radInPlaceMode;
        private TextBox txtCopyRoot;
        private Button btnBrowseCopyRoot;
        private CheckBox chkCloseRunning;
        private CheckBox chkCreateShortcut;
        private CheckBox chkUnlockReasoning;
        private CheckBox chkDefaultZhCn;

        private Label lblSubtitle;
        private Label lblInstallBadge;
        private Label lblStatusDetail;

        private Button btnApply;
        private Button btnRestore;
        private Button btnLaunch;
        private Button btnCopyLog;

        private ProgressBar progressBar;
        private Label lblProgress;
        private TextBox txtLog;

        private List<CodexInstallInfo> detectedInstalls = new List<CodexInstallInfo>();
        private string lastLaunchedExe = string.Empty;
        private bool isBusy = false;

        public MainForm()
        {
            InitializeUi();
            Shown += OnFormShown;
        }

        private void InitializeUi()
        {
            AutoScaleMode = AutoScaleMode.Font;
            Font = new Font("Microsoft YaHei UI", 9F, FontStyle.Regular);
            Text = "Codex App Fast 模式一键开启工具 v1.4.1 (Windows)";
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(860, 690);
            MinimumSize = new Size(760, 620);
            BackColor = Color.FromArgb(247, 249, 252);

            TableLayoutPanel root = new TableLayoutPanel();
            root.Dock = DockStyle.Fill;
            root.ColumnCount = 1;
            root.RowCount = 2;
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.Margin = new Padding(0);
            root.Padding = new Padding(0);
            Controls.Add(root);

            // Header Banner (AutoSize, DPI-safe)
            TableLayoutPanel header = new TableLayoutPanel();
            header.Dock = DockStyle.Fill;
            header.AutoSize = true;
            header.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            header.BackColor = Color.FromArgb(22, 34, 56);
            header.ColumnCount = 1;
            header.RowCount = 2;
            header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            header.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            header.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            header.Padding = new Padding(18, 12, 18, 12);
            header.Margin = new Padding(0);

            Label lblTitle = new Label();
            lblTitle.Text = "Codex App Fast 模式一键开启工具";
            lblTitle.ForeColor = Color.White;
            lblTitle.Font = new Font("Microsoft YaHei UI", 13F, FontStyle.Bold);
            lblTitle.AutoSize = true;
            lblTitle.Margin = new Padding(0, 0, 0, 4);

            lblSubtitle = new Label();
            lblSubtitle.Text = "解决使用中转站 API Key 时界面不显示 Fast 开关的问题 · 纯离线内置解包与 Fuses 修改 · 无需 Node.js";
            lblSubtitle.ForeColor = Color.FromArgb(196, 212, 236);
            lblSubtitle.Font = new Font("Microsoft YaHei UI", 8.8F, FontStyle.Regular);
            lblSubtitle.AutoSize = true;
            lblSubtitle.Margin = new Padding(0);

            header.Controls.Add(lblTitle, 0, 0);
            header.Controls.Add(lblSubtitle, 0, 1);
            root.Controls.Add(header, 0, 0);

            // Main Body Layout (all rows AutoSize except Log = 100%)
            TableLayoutPanel body = new TableLayoutPanel();
            body.Dock = DockStyle.Fill;
            body.Padding = new Padding(14, 10, 14, 12);
            body.ColumnCount = 1;
            body.RowCount = 7;
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            body.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // Group 1
            body.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // Group 2
            body.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // Status summary
            body.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // Action buttons
            body.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // Progress bar
            body.RowStyles.Add(new RowStyle(SizeType.AutoSize)); // Progress text + Copy log
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100F)); // Log box
            root.Controls.Add(body, 0, 1);

            // Group 1: Codex Location
            GroupBox grpSource = new GroupBox();
            grpSource.Text = "1. Codex App 安装位置";
            grpSource.Dock = DockStyle.Fill;
            grpSource.AutoSize = true;
            grpSource.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            grpSource.Padding = new Padding(10, 6, 10, 8);
            grpSource.Margin = new Padding(0, 0, 0, 8);

            TableLayoutPanel tblSource = new TableLayoutPanel();
            tblSource.Dock = DockStyle.Fill;
            tblSource.AutoSize = true;
            tblSource.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            tblSource.ColumnCount = 4;
            tblSource.RowCount = 3;
            tblSource.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            tblSource.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            tblSource.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            tblSource.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            tblSource.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            tblSource.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            tblSource.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            Label lblDetected = new Label();
            lblDetected.Text = "自动检测结果：";
            lblDetected.AutoSize = true;
            lblDetected.Anchor = AnchorStyles.Left;
            lblDetected.Margin = new Padding(0, 4, 6, 4);

            cmbDetected = new ComboBox();
            cmbDetected.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbDetected.Dock = DockStyle.Fill;
            cmbDetected.Margin = new Padding(0, 3, 6, 3);
            cmbDetected.SelectedIndexChanged += OnDetectedSelectionChanged;

            btnRefresh = CreateNiceButton("重新检测");
            btnRefresh.Click += delegate { RunDetection(); };

            Label lblPath = new Label();
            lblPath.Text = "当前目标路径：";
            lblPath.AutoSize = true;
            lblPath.Anchor = AnchorStyles.Left;
            lblPath.Margin = new Padding(0, 4, 6, 4);

            txtSourcePath = new TextBox();
            txtSourcePath.Dock = DockStyle.Fill;
            txtSourcePath.Margin = new Padding(0, 4, 6, 4);
            txtSourcePath.Leave += delegate { RefreshInspectStatus(); };

            btnBrowseFolder = CreateNiceButton("选文件夹...");
            btnBrowseFolder.Click += OnBrowseFolderClick;

            btnBrowseExe = CreateNiceButton("选 Codex.exe");
            btnBrowseExe.Click += OnBrowseExeClick;

            lblInstallBadge = new Label();
            lblInstallBadge.Text = "状态：等待检测...";
            lblInstallBadge.AutoSize = true;
            lblInstallBadge.ForeColor = Color.FromArgb(40, 82, 140);
            lblInstallBadge.Margin = new Padding(0, 6, 0, 2);

            tblSource.Controls.Add(lblDetected, 0, 0);
            tblSource.Controls.Add(cmbDetected, 1, 0);
            tblSource.SetColumnSpan(cmbDetected, 2);
            tblSource.Controls.Add(btnRefresh, 3, 0);

            tblSource.Controls.Add(lblPath, 0, 1);
            tblSource.Controls.Add(txtSourcePath, 1, 1);
            tblSource.Controls.Add(btnBrowseFolder, 2, 1);
            tblSource.Controls.Add(btnBrowseExe, 3, 1);

            tblSource.Controls.Add(lblInstallBadge, 0, 2);
            tblSource.SetColumnSpan(lblInstallBadge, 4);

            grpSource.Controls.Add(tblSource);
            body.Controls.Add(grpSource, 0, 0);

            // Group 2: Patch Mode & Options
            GroupBox grpOptions = new GroupBox();
            grpOptions.Text = "2. 开启方式";
            grpOptions.Dock = DockStyle.Fill;
            grpOptions.AutoSize = true;
            grpOptions.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            grpOptions.Padding = new Padding(10, 6, 10, 8);
            grpOptions.Margin = new Padding(0, 0, 0, 8);

            TableLayoutPanel tblOptions = new TableLayoutPanel();
            tblOptions.Dock = DockStyle.Fill;
            tblOptions.AutoSize = true;
            tblOptions.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            tblOptions.ColumnCount = 3;
            tblOptions.RowCount = 4;
            tblOptions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            tblOptions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            tblOptions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            tblOptions.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            tblOptions.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            tblOptions.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            tblOptions.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            radCopyMode = new RadioButton();
            radCopyMode.Text = "独立副本模式（推荐微软商店版：复制到可写目录开启，不改动原版）";
            radCopyMode.AutoSize = true;
            radCopyMode.Checked = true;
            radCopyMode.Margin = new Padding(0, 2, 0, 4);
            radCopyMode.CheckedChanged += OnModeChanged;

            Label lblCopyRoot = new Label();
            lblCopyRoot.Text = "副本存放目录：";
            lblCopyRoot.AutoSize = true;
            lblCopyRoot.Anchor = AnchorStyles.Left;
            lblCopyRoot.Margin = new Padding(20, 4, 6, 4);

            txtCopyRoot = new TextBox();
            txtCopyRoot.Text = CodexLocator.GetDefaultCopyOutputRoot();
            txtCopyRoot.Dock = DockStyle.Fill;
            txtCopyRoot.Margin = new Padding(0, 4, 6, 4);

            btnBrowseCopyRoot = CreateNiceButton("更改目录...");
            btnBrowseCopyRoot.Click += OnBrowseCopyRootClick;

            radInPlaceMode = new RadioButton();
            radInPlaceMode.Text = "原地修改模式（仅限普通可写安装目录，自动备份 .fastbak 支持一键还原）";
            radInPlaceMode.AutoSize = true;
            radInPlaceMode.Margin = new Padding(0, 4, 0, 4);
            radInPlaceMode.CheckedChanged += OnModeChanged;

            FlowLayoutPanel flowChecks = new FlowLayoutPanel();
            flowChecks.Dock = DockStyle.Fill;
            flowChecks.AutoSize = true;
            flowChecks.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            flowChecks.WrapContents = true;
            flowChecks.Margin = new Padding(0, 4, 0, 0);

            chkCloseRunning = new CheckBox();
            chkCloseRunning.Text = "自动关闭正在运行的 Codex 进程";
            chkCloseRunning.AutoSize = true;
            chkCloseRunning.Checked = true;
            chkCloseRunning.Margin = new Padding(0, 2, 18, 2);

            chkCreateShortcut = new CheckBox();
            chkCreateShortcut.Text = "在桌面创建“Codex (Fast模式)”快捷方式";
            chkCreateShortcut.AutoSize = true;
            chkCreateShortcut.Checked = true;
            chkCreateShortcut.Margin = new Padding(0, 2, 18, 2);

            chkUnlockReasoning = new CheckBox();
            chkUnlockReasoning.Text = "解锁全部思考等级（直接放行 max / ultra）";
            chkUnlockReasoning.AutoSize = true;
            chkUnlockReasoning.Checked = true;
            chkUnlockReasoning.Margin = new Padding(0, 2, 18, 2);

            chkDefaultZhCn = new CheckBox();
            chkDefaultZhCn.Text = "界面永久默认简体中文（修复中转重启恢复英文）";
            chkDefaultZhCn.AutoSize = true;
            chkDefaultZhCn.Checked = true;
            chkDefaultZhCn.Margin = new Padding(0, 2, 0, 2);

            flowChecks.Controls.Add(chkCloseRunning);
            flowChecks.Controls.Add(chkCreateShortcut);
            flowChecks.Controls.Add(chkUnlockReasoning);
            flowChecks.Controls.Add(chkDefaultZhCn);

            tblOptions.Controls.Add(radCopyMode, 0, 0);
            tblOptions.SetColumnSpan(radCopyMode, 3);
            tblOptions.Controls.Add(lblCopyRoot, 0, 1);
            tblOptions.Controls.Add(txtCopyRoot, 1, 1);
            tblOptions.Controls.Add(btnBrowseCopyRoot, 2, 1);
            tblOptions.Controls.Add(radInPlaceMode, 0, 2);
            tblOptions.SetColumnSpan(radInPlaceMode, 3);
            tblOptions.Controls.Add(flowChecks, 0, 3);
            tblOptions.SetColumnSpan(flowChecks, 3);

            grpOptions.Controls.Add(tblOptions);
            body.Controls.Add(grpOptions, 0, 1);

            // Status summary
            lblStatusDetail = new Label();
            lblStatusDetail.Text = "提示：若为 Microsoft Store 商店版 Codex，直接点击下方蓝色按钮即可自动生成 Fast 独立副本。";
            lblStatusDetail.AutoSize = true;
            lblStatusDetail.ForeColor = Color.FromArgb(75, 85, 99);
            lblStatusDetail.Margin = new Padding(2, 0, 2, 8);
            body.Controls.Add(lblStatusDetail, 0, 2);

            // Action Buttons row
            TableLayoutPanel tblButtons = new TableLayoutPanel();
            tblButtons.Dock = DockStyle.Fill;
            tblButtons.AutoSize = true;
            tblButtons.ColumnCount = 3;
            tblButtons.RowCount = 1;
            tblButtons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38F));
            tblButtons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30F));
            tblButtons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 32F));
            tblButtons.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            tblButtons.Margin = new Padding(0, 0, 0, 8);

            btnApply = new Button();
            btnApply.Text = "一键开启 Fast 模式";
            btnApply.Dock = DockStyle.Fill;
            btnApply.AutoSize = true;
            btnApply.Padding = new Padding(8, 8, 8, 8);
            btnApply.BackColor = Color.FromArgb(24, 114, 224);
            btnApply.ForeColor = Color.White;
            btnApply.FlatStyle = FlatStyle.Flat;
            btnApply.FlatAppearance.BorderSize = 0;
            btnApply.Font = new Font("Microsoft YaHei UI", 10F, FontStyle.Bold);
            btnApply.Margin = new Padding(0, 0, 8, 0);
            btnApply.Click += OnApplyClick;

            btnRestore = new Button();
            btnRestore.Text = "一键还原 / 清理副本";
            btnRestore.Dock = DockStyle.Fill;
            btnRestore.AutoSize = true;
            btnRestore.Padding = new Padding(8, 8, 8, 8);
            btnRestore.Margin = new Padding(0, 0, 8, 0);
            btnRestore.Click += OnRestoreClick;

            btnLaunch = new Button();
            btnLaunch.Text = "启动 Codex (Fast)";
            btnLaunch.Dock = DockStyle.Fill;
            btnLaunch.AutoSize = true;
            btnLaunch.Padding = new Padding(8, 8, 8, 8);
            btnLaunch.Font = new Font("Microsoft YaHei UI", 9.5F, FontStyle.Bold);
            btnLaunch.Enabled = false;
            btnLaunch.Margin = new Padding(0);
            btnLaunch.Click += OnLaunchClick;

            tblButtons.Controls.Add(btnApply, 0, 0);
            tblButtons.Controls.Add(btnRestore, 1, 0);
            tblButtons.Controls.Add(btnLaunch, 2, 0);
            body.Controls.Add(tblButtons, 0, 3);

            // Progress bar
            progressBar = new ProgressBar();
            progressBar.Dock = DockStyle.Fill;
            progressBar.Height = 16;
            progressBar.Minimum = 0;
            progressBar.Maximum = 100;
            progressBar.Margin = new Padding(0, 0, 0, 4);
            body.Controls.Add(progressBar, 0, 4);

            // Progress status + Copy Log button
            TableLayoutPanel tblProg = new TableLayoutPanel();
            tblProg.Dock = DockStyle.Fill;
            tblProg.AutoSize = true;
            tblProg.ColumnCount = 2;
            tblProg.RowCount = 1;
            tblProg.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            tblProg.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            tblProg.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            tblProg.Margin = new Padding(0, 0, 0, 4);

            lblProgress = new Label();
            lblProgress.Text = "就绪";
            lblProgress.AutoSize = true;
            lblProgress.Anchor = AnchorStyles.Left;
            lblProgress.ForeColor = Color.FromArgb(55, 65, 81);

            btnCopyLog = CreateNiceButton("复制日志");
            btnCopyLog.Margin = new Padding(6, 0, 0, 0);
            btnCopyLog.Click += OnCopyLogClick;

            tblProg.Controls.Add(lblProgress, 0, 0);
            tblProg.Controls.Add(btnCopyLog, 1, 0);
            body.Controls.Add(tblProg, 0, 5);

            // Log Box
            txtLog = new TextBox();
            txtLog.Multiline = true;
            txtLog.ReadOnly = true;
            txtLog.ScrollBars = ScrollBars.Vertical;
            txtLog.Dock = DockStyle.Fill;
            txtLog.BackColor = Color.FromArgb(20, 24, 33);
            txtLog.ForeColor = Color.FromArgb(224, 232, 242);
            txtLog.Font = new Font("Consolas", 9F, FontStyle.Regular);
            txtLog.Margin = new Padding(0);
            body.Controls.Add(txtLog, 0, 6);

            Resize += delegate { UpdateLabelWrapWidths(); };
        }

        private static Button CreateNiceButton(string text)
        {
            Button btn = new Button();
            btn.Text = text;
            btn.AutoSize = true;
            btn.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            btn.Padding = new Padding(10, 3, 10, 3);
            btn.Margin = new Padding(4, 2, 0, 2);
            return btn;
        }

        private void UpdateLabelWrapWidths()
        {
            int maxW = Math.Max(400, ClientSize.Width - 64);
            if (lblSubtitle != null) lblSubtitle.MaximumSize = new Size(maxW, 0);
            if (lblInstallBadge != null) lblInstallBadge.MaximumSize = new Size(maxW, 0);
            if (lblStatusDetail != null) lblStatusDetail.MaximumSize = new Size(maxW, 0);
        }

        private void OnFormShown(object sender, EventArgs e)
        {
            UpdateLabelWrapWidths();
            RunDetection();
        }

        private void RunDetection()
        {
            AppendLog("正在自动检测本机 Codex App 安装位置...");
            detectedInstalls = CodexLocator.DetectAll();
            cmbDetected.Items.Clear();

            if (detectedInstalls.Count == 0)
            {
                cmbDetected.Items.Add("（未自动检测到 Codex App，请手动选择安装文件夹或 Codex.exe）");
                cmbDetected.SelectedIndex = 0;
                lblInstallBadge.Text = "状态：未检测到 Codex App。请点击右侧“选文件夹...”或“选 Codex.exe”。";
                lblInstallBadge.ForeColor = Color.FromArgb(180, 60, 40);
                AppendLog("未自动检测到 Codex App。请确认已安装 Codex App，或手动选择其目录。");
                UpdateLaunchButtonState();
                return;
            }

            foreach (CodexInstallInfo info in detectedInstalls)
            {
                string ver = string.IsNullOrEmpty(info.Version) ? string.Empty : (" v" + info.Version);
                cmbDetected.Items.Add(string.Format("[{0}{1}] {2}", info.DisplayName, ver, info.AppDir));
            }

            cmbDetected.SelectedIndex = 0;
            AppendLog(string.Format("自动检测到 {0} 个 Codex 安装位置。", detectedInstalls.Count));
        }

        private void OnDetectedSelectionChanged(object sender, EventArgs e)
        {
            int idx = cmbDetected.SelectedIndex;
            if (idx >= 0 && idx < detectedInstalls.Count)
            {
                CodexInstallInfo info = detectedInstalls[idx];
                txtSourcePath.Text = info.AppDir;
                if (info.Kind == InstallKind.MsixStore || !info.IsWritable)
                {
                    radCopyMode.Checked = true;
                }
                else if (info.Kind == InstallKind.WritableDir)
                {
                    radInPlaceMode.Checked = true;
                }
                RefreshInspectStatus();
            }
        }

        private void OnModeChanged(object sender, EventArgs e)
        {
            bool copy = radCopyMode.Checked;
            txtCopyRoot.Enabled = copy && !isBusy;
            btnBrowseCopyRoot.Enabled = copy && !isBusy;
        }

        private void RefreshInspectStatus()
        {
            string path = txtSourcePath.Text.Trim();
            if (string.IsNullOrEmpty(path))
            {
                return;
            }

            StatusReport status = PatchEngine.Inspect(path);
            if (status.Install == null)
            {
                lblInstallBadge.Text = "状态：未识别为有效 Codex 目录（需要包含 Codex.exe 与 resources 文件夹）。";
                lblInstallBadge.ForeColor = Color.FromArgb(180, 60, 40);
                UpdateLaunchButtonState();
                return;
            }

            string fuseText = "未知";
            if (status.Fuses != null)
            {
                if (status.Fuses.Found)
                {
                    fuseText = status.Fuses.AllTargetFusesDisabled ? "已关闭保护" : "原版开启保护";
                }
                else
                {
                    fuseText = status.Install.Kind == InstallKind.MsixStore
                        ? "商店版受限（复制到独立副本后自动读取并修改）"
                        : "读取提示：" + status.Fuses.ErrorMessage;
                    if (!string.IsNullOrEmpty(status.Fuses.ErrorMessage))
                    {
                        AppendLog("Fuses 预检提示：" + status.Fuses.ErrorMessage);
                    }
                }
            }

            lblInstallBadge.Text = string.Format("类型：{0} | Fast 补丁：{1} | Fuses：{2}",
                status.Install.DisplayName,
                status.FastPatchDetected ? "已生效" : "未开启",
                fuseText);

            lblInstallBadge.ForeColor = status.FastPatchDetected && status.Fuses != null && status.Fuses.AllTargetFusesDisabled
                ? Color.FromArgb(20, 128, 61)
                : Color.FromArgb(30, 82, 148);

            lblStatusDetail.Text = status.Summary;

            if (status.FastPatchDetected && status.Fuses != null && status.Fuses.AllTargetFusesDisabled)
            {
                lastLaunchedExe = status.Install.ExecutablePath;
            }

            UpdateLaunchButtonState();
        }

        private void UpdateLaunchButtonState()
        {
            string candidateExe = lastLaunchedExe;
            if (string.IsNullOrEmpty(candidateExe) || !File.Exists(candidateExe))
            {
                string copyAppDir = Path.Combine(txtCopyRoot.Text.Trim(), "app");
                CodexInstallInfo copyInfo = CodexLocator.TryResolveFromPath(copyAppDir);
                if (copyInfo != null && File.Exists(copyInfo.ExecutablePath))
                {
                    candidateExe = copyInfo.ExecutablePath;
                    lastLaunchedExe = copyInfo.ExecutablePath;
                }
            }

            btnLaunch.Enabled = !isBusy && !string.IsNullOrEmpty(candidateExe) && File.Exists(candidateExe);
        }

        private void OnBrowseFolderClick(object sender, EventArgs e)
        {
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = "请选择 Codex App 所在目录（包含 Codex.exe 或 resources 的文件夹）";
                if (Directory.Exists(txtSourcePath.Text.Trim()))
                {
                    dlg.SelectedPath = txtSourcePath.Text.Trim();
                }

                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    txtSourcePath.Text = dlg.SelectedPath;
                    RefreshInspectStatus();
                }
            }
        }

        private void OnBrowseExeClick(object sender, EventArgs e)
        {
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Title = "选择 Codex.exe（注意选择主程序目录的 Codex.exe，不要选 resources\\codex.exe）";
                dlg.Filter = "Codex 主程序 (Codex.exe)|Codex.exe|所有可执行文件 (*.exe)|*.exe";
                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    txtSourcePath.Text = dlg.FileName;
                    RefreshInspectStatus();
                }
            }
        }

        private void OnBrowseCopyRootClick(object sender, EventArgs e)
        {
            using (FolderBrowserDialog dlg = new FolderBrowserDialog())
            {
                dlg.Description = "选择独立副本存放目录（需当前用户可写）";
                if (Directory.Exists(txtCopyRoot.Text.Trim()))
                {
                    dlg.SelectedPath = txtCopyRoot.Text.Trim();
                }

                if (dlg.ShowDialog(this) == DialogResult.OK)
                {
                    txtCopyRoot.Text = dlg.SelectedPath;
                }
            }
        }

        private void OnCopyLogClick(object sender, EventArgs e)
        {
            try
            {
                if (!string.IsNullOrEmpty(txtLog.Text))
                {
                    Clipboard.SetText(txtLog.Text);
                    lblProgress.Text = "已复制日志到剪贴板";
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "复制失败：" + ex.Message, "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void OnApplyClick(object sender, EventArgs e)
        {
            string sourcePath = txtSourcePath.Text.Trim();
            if (string.IsNullOrEmpty(sourcePath))
            {
                MessageBox.Show(this, "请先检测或选择 Codex App 的路径。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            PatchOptions options = new PatchOptions
            {
                SourcePath = sourcePath,
                Mode = radCopyMode.Checked ? PatchMode.CopyMode : PatchMode.InPlaceMode,
                CopyOutputRoot = txtCopyRoot.Text.Trim(),
                CloseRunningCodex = chkCloseRunning.Checked,
                CreateDesktopShortcut = chkCreateShortcut.Checked,
                UnlockReasoningLevels = chkUnlockReasoning.Checked,
                DefaultSimplifiedChinese = chkDefaultZhCn.Checked
            };

            SetBusy(true, "正在执行一键开启...");
            AppendLog("==========================================");
            AppendLog("开始一键开启 Codex App Fast 模式...");

            Thread worker = new Thread(delegate()
            {
                PatchResult result = PatchEngine.Apply(
                    options,
                    delegate(int pct, string statusText)
                    {
                        SafeUiInvoke(delegate
                        {
                            progressBar.Value = pct;
                            lblProgress.Text = statusText;
                        });
                    },
                    delegate(string logLine)
                    {
                        SafeUiInvoke(delegate { AppendLog(logLine); });
                    });

                SafeUiInvoke(delegate
                {
                    SetBusy(false, result.Success ? "开启完成！" : "开启失败");
                    if (result.Success)
                    {
                        lastLaunchedExe = result.TargetExecutable;
                        RefreshInspectStatus();
                        UpdateLaunchButtonState();

                        string extra = string.IsNullOrEmpty(result.ShortcutPath)
                            ? string.Empty
                            : ("\r\n桌面快捷方式：" + result.ShortcutPath);
                        MessageBox.Show(
                            this,
                            "Codex App Fast 模式已成功开启！\r\n\r\n" +
                            "目标程序：" + result.TargetExecutable + extra + "\r\n\r\n" +
                            "点击“启动 Codex (Fast)”或桌面快捷方式打开后，进入 设置 -> General 即可看到 Fast 开关。",
                            "开启成功",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Information);
                    }
                    else
                    {
                        MessageBox.Show(
                            this,
                            "开启失败：\r\n" + result.ErrorMessage + "\r\n\r\n可点击“复制日志”把底部诊断日志发出来排查。",
                            "开启失败",
                            MessageBoxButtons.OK,
                            MessageBoxIcon.Error);
                    }
                });
            });
            worker.IsBackground = true;
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
        }

        private void OnRestoreClick(object sender, EventArgs e)
        {
            string target = radCopyMode.Checked
                ? Path.Combine(txtCopyRoot.Text.Trim(), "app")
                : txtSourcePath.Text.Trim();

            if (!Directory.Exists(target) && !File.Exists(target))
            {
                target = txtSourcePath.Text.Trim();
            }

            DialogResult confirm = MessageBox.Show(
                this,
                "确定要执行还原 / 清理吗？\r\n目标：" + target + "\r\n\r\n" +
                "- 若为独立副本模式：将删除生成的独立副本与快捷方式（原版不受影响）。\r\n" +
                "- 若为原地修改模式：将从 .fastbak 恢复原始 app.asar 与 Codex.exe。",
                "确认还原",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Question);

            if (confirm != DialogResult.Yes)
            {
                return;
            }

            bool closeRunning = chkCloseRunning.Checked;
            SetBusy(true, "正在执行还原...");
            AppendLog("==========================================");
            AppendLog("开始还原 / 清理...");

            Thread worker = new Thread(delegate()
            {
                RestoreResult result = PatchEngine.Restore(
                    target,
                    closeRunning,
                    delegate(string logLine)
                    {
                        SafeUiInvoke(delegate { AppendLog(logLine); });
                    });

                SafeUiInvoke(delegate
                {
                    SetBusy(false, result.Success ? "还原完成" : "还原失败");
                    if (result.Success)
                    {
                        lastLaunchedExe = string.Empty;
                        RunDetection();
                        MessageBox.Show(this, result.Message, "还原完成", MessageBoxButtons.OK, MessageBoxIcon.Information);
                    }
                    else
                    {
                        MessageBox.Show(this, result.ErrorMessage, "还原失败", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    }
                });
            });
            worker.IsBackground = true;
            worker.SetApartmentState(ApartmentState.STA);
            worker.Start();
        }

        private void OnLaunchClick(object sender, EventArgs e)
        {
            if (string.IsNullOrEmpty(lastLaunchedExe) || !File.Exists(lastLaunchedExe))
            {
                MessageBox.Show(this, "未找到已开启的 Codex.exe，请先点击“一键开启 Fast 模式”。", "提示", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = lastLaunchedExe;
                psi.WorkingDirectory = Path.GetDirectoryName(lastLaunchedExe);
                psi.UseShellExecute = true;
                Process.Start(psi);
                AppendLog("已启动：" + lastLaunchedExe);
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "启动失败：" + ex.Message, "错误", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        private void SetBusy(bool busy, string status)
        {
            isBusy = busy;
            cmbDetected.Enabled = !busy;
            txtSourcePath.Enabled = !busy;
            btnRefresh.Enabled = !busy;
            btnBrowseFolder.Enabled = !busy;
            btnBrowseExe.Enabled = !busy;
            radCopyMode.Enabled = !busy;
            radInPlaceMode.Enabled = !busy;
            txtCopyRoot.Enabled = !busy && radCopyMode.Checked;
            btnBrowseCopyRoot.Enabled = !busy && radCopyMode.Checked;
            chkCloseRunning.Enabled = !busy;
            chkCreateShortcut.Enabled = !busy;
            chkUnlockReasoning.Enabled = !busy;
            chkDefaultZhCn.Enabled = !busy;
            btnApply.Enabled = !busy;
            btnRestore.Enabled = !busy;
            lblProgress.Text = status;
            if (!busy)
            {
                progressBar.Value = 0;
            }
            UpdateLaunchButtonState();
        }

        private void AppendLog(string message)
        {
            string line = string.Format("[{0}] {1}{2}", DateTime.Now.ToString("HH:mm:ss"), message, Environment.NewLine);
            txtLog.AppendText(line);
        }

        private void SafeUiInvoke(Action action)
        {
            if (IsDisposed)
            {
                return;
            }
            if (InvokeRequired)
            {
                BeginInvoke(action);
            }
            else
            {
                action();
            }
        }
    }
}
