using System.Drawing;
using System.Text;
using GuessNumber.App.Controls;
using GuessNumber.Core.Models;
using GuessNumber.Core.Network;
using GuessNumber.Core.Storage;

namespace GuessNumber.App;

public sealed class MainForm : Form
{
    private static readonly Color BgWindow = Color.FromArgb(15, 23, 42);
    private static readonly Color BgCard = Color.FromArgb(30, 41, 59);
    private static readonly Color BgSubCard = Color.FromArgb(20, 29, 46);
    private static readonly Color TextPrimary = Color.FromArgb(241, 245, 249);
    private static readonly Color TextMuted = Color.FromArgb(148, 163, 184);
    private static readonly Color AccentBlue = Color.FromArgb(37, 99, 235);
    private static readonly Color AccentGreen = Color.FromArgb(5, 150, 105);
    private static readonly Color AccentRed = Color.FromArgb(220, 38, 38);
    private static readonly Color AccentPurple = Color.FromArgb(109, 40, 217);

    private readonly JsonGameStorage _storage = new();
    private readonly Panel _rootPanel = new() { Dock = DockStyle.Fill, Padding = new Padding(16) };
    private readonly System.Windows.Forms.Timer _pollTimer = new() { Interval = 60 };

    private GuessTcpServer? _server;
    private GuessTcpClient? _client;
    private PublicGameState _gameState = new();
    private string _currentView = "home";
    private DateTimeOffset? _turnDeadline;

    // Home inputs
    private TextBox _hostNameBox = null!;
    private TextBox _hostPortBox = null!;
    private TextBox _initMinBox = null!;
    private TextBox _initMaxBox = null!;
    private TextBox _roundsBox = null!;
    private TextBox _timeoutBox = null!;
    private TextBox _shiftStepBox = null!;
    private ComboBox _moveModeCombo = null!;

    private TextBox _clientNameBox = null!;
    private TextBox _clientIpBox = null!;
    private TextBox _clientPortBox = null!;
    private Button _scanBtn = null!;
    private FlowLayoutPanel _lanListPanel = null!;

    // Lobby controls
    private Label _lobbyRulesLabel = null!;
    private FlowLayoutPanel _lobbyPlayersPanel = null!;
    private Button? _startGameBtn;

    // Game controls
    private Label _roundBadge = null!;
    private Label _modeBadge = null!;
    private Label _timerLabel = null!;
    private Label _turnBanner = null!;
    private Label _minValueLabel = null!;
    private Label _maxValueLabel = null!;
    private RangeBarControl _rangeBar = null!;
    private Label _feedbackLabel = null!;
    private TextBox _guessBox = null!;
    private Button _midBtn = null!;
    private Button _guessBtn = null!;
    private Panel _roundActionPanel = null!;
    private Label _roundActionLabel = null!;
    private Button _roundActionBtn = null!;
    private FlowLayoutPanel _scoreboardPanel = null!;

    // Shared log + chat
    private RichTextBox? _logBox;
    private TextBox? _chatBox;

    public MainForm()
    {
        Text = "Guess the Number — Multijoueur TCP & Nombre Mobile (C#)";
        Size = new Size(1160, 760);
        MinimumSize = new Size(980, 680);
        StartPosition = FormStartPosition.CenterScreen;
        BackColor = BgWindow;
        ForeColor = TextPrimary;
        Font = new Font("Segoe UI", 9.5f);

        Controls.Add(_rootPanel);
        _pollTimer.Tick += (_, _) => PollNetworkEvents();
        _pollTimer.Start();

        FormClosing += (_, _) => CleanupNetwork();
        ShowHomeView();
    }

    private void ClearView()
    {
        _rootPanel.Controls.Clear();
        _logBox = null;
        _chatBox = null;
        _startGameBtn = null;
    }

    private bool IsHost => _server is not null || (_client is not null && _client.IsHost);

    // =========================================================================
    // VUE ACCUEIL
    // =========================================================================

    private void ShowHomeView()
    {
        ClearView();
        _currentView = "home";

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 3
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 64));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _rootPanel.Controls.Add(layout);

        // Header
        var header = MakeCardPanel();
        header.Dock = DockStyle.Fill;
        header.Padding = new Padding(16, 10, 16, 10);
        var title = new Label
        {
            Text = "🎯 Guess the Number — Réseau TCP (C#)",
            Font = new Font("Segoe UI", 17f, FontStyle.Bold),
            ForeColor = TextPrimary,
            AutoSize = true,
            Dock = DockStyle.Left,
            TextAlign = ContentAlignment.MiddleLeft
        };
        var histBtn = MakeButton("📊 Historique & Classement (JSON)", Color.FromArgb(51, 65, 85), 250, 38);
        histBtn.Dock = DockStyle.Right;
        histBtn.Click += (_, _) => ShowHistoryView();
        header.Controls.Add(title);
        header.Controls.Add(histBtn);
        layout.Controls.Add(header, 0, 0);

        // Info rules banner
        var infoPanel = new Panel { Dock = DockStyle.Fill, BackColor = BgSubCard, Margin = new Padding(0, 8, 0, 8), Padding = new Padding(14, 8, 14, 8) };
        infoPanel.Controls.Add(new Label
        {
            Dock = DockStyle.Fill,
            Text = "Règle : Chaque essai ajuste les bornes [MIN, MAX] (trop petit → nouveau MIN, trop grand → nouveau MAX) et le nombre secret se déplace à l'intérieur des bornes ! L'hébergeur sauvegarde chaque partie en JSON.",
            ForeColor = Color.FromArgb(203, 213, 225),
            TextAlign = ContentAlignment.MiddleLeft
        });
        layout.Controls.Add(infoPanel, 0, 1);

        // Columns: Host vs Client
        var cols = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 2,
            RowCount = 1
        };
        cols.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        cols.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        layout.Controls.Add(cols, 0, 2);

        cols.Controls.Add(BuildHostCard(), 0, 0);
        cols.Controls.Add(BuildClientCard(), 1, 0);
    }

    private Panel BuildHostCard()
    {
        var card = MakeCardPanel();
        card.Dock = DockStyle.Fill;
        card.Margin = new Padding(0, 0, 8, 0);
        card.Padding = new Padding(20);

        var title = new Label
        {
            Text = "🖥️ Héberger une partie (Serveur TCP)",
            Font = new Font("Segoe UI", 13.5f, FontStyle.Bold),
            Dock = DockStyle.Top,
            Height = 36
        };

        var form = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 310,
            ColumnCount = 2,
            RowCount = 8,
            Padding = new Padding(0, 8, 0, 8)
        };
        form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54));
        form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46));

        _hostNameBox = MakeTextBox("Hôte");
        _hostPortBox = MakeTextBox(ProtocolConstants.DefaultTcpPort.ToString());
        _initMinBox = MakeTextBox("1");
        _initMaxBox = MakeTextBox("100");
        _roundsBox = MakeTextBox("3");
        _timeoutBox = MakeTextBox("25");
        _shiftStepBox = MakeTextBox("10");

        _moveModeCombo = new ComboBox
        {
            Dock = DockStyle.Fill,
            DropDownStyle = ComboBoxStyle.DropDownList,
            BackColor = BgSubCard,
            ForeColor = TextPrimary,
            FlatStyle = FlatStyle.Flat
        };
        foreach (MoveMode m in Enum.GetValues<MoveMode>())
            _moveModeCombo.Items.Add(m.ToLabel());
        _moveModeCombo.SelectedIndex = 0;

        AddFormRow(form, 0, "Votre pseudo :", _hostNameBox);
        AddFormRow(form, 1, "Port TCP :", _hostPortBox);
        AddFormRow(form, 2, "Borne Min initiale :", _initMinBox);
        AddFormRow(form, 3, "Borne Max initiale :", _initMaxBox);
        AddFormRow(form, 4, "Nombre de manches :", _roundsBox);
        AddFormRow(form, 5, "Chrono par tour (sec, 0=off) :", _timeoutBox);
        AddFormRow(form, 6, "Pas (si mode décalage ±) :", _shiftStepBox);
        AddFormRow(form, 7, "Déplacement du nombre :", _moveModeCombo);

        var ipsLabel = new Label
        {
            Text = $"IPs locales détectées : {string.Join(", ", ProtocolHelper.GetLocalIPv4Addresses())}",
            ForeColor = TextMuted,
            Dock = DockStyle.Top,
            Height = 28
        };

        var startBtn = MakeButton("🚀 Démarrer le serveur TCP & Créer le salon", AccentBlue, 200, 44);
        startBtn.Dock = DockStyle.Top;
        startBtn.Font = new Font("Segoe UI", 10.5f, FontStyle.Bold);
        startBtn.Click += async (_, _) => await StartHostingAsync();

        card.Controls.Add(startBtn);
        card.Controls.Add(ipsLabel);
        card.Controls.Add(form);
        card.Controls.Add(title);
        return card;
    }

    private Panel BuildClientCard()
    {
        var card = MakeCardPanel();
        card.Dock = DockStyle.Fill;
        card.Margin = new Padding(8, 0, 0, 0);
        card.Padding = new Padding(20);

        var title = new Label
        {
            Text = "🌐 Rejoindre une partie (Client TCP)",
            Font = new Font("Segoe UI", 13.5f, FontStyle.Bold),
            Dock = DockStyle.Top,
            Height = 36
        };

        var form = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 126,
            ColumnCount = 2,
            RowCount = 3,
            Padding = new Padding(0, 8, 0, 8)
        };
        form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 46));
        form.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 54));

        _clientNameBox = MakeTextBox("Joueur");
        _clientIpBox = MakeTextBox("127.0.0.1");
        _clientPortBox = MakeTextBox(ProtocolConstants.DefaultTcpPort.ToString());

        AddFormRow(form, 0, "Votre pseudo :", _clientNameBox);
        AddFormRow(form, 1, "Adresse IP serveur :", _clientIpBox);
        AddFormRow(form, 2, "Port TCP :", _clientPortBox);

        var joinBtn = MakeButton("🔗 Se connecter en TCP", AccentGreen, 200, 44);
        joinBtn.Dock = DockStyle.Top;
        joinBtn.Font = new Font("Segoe UI", 10.5f, FontStyle.Bold);
        joinBtn.Click += async (_, _) => await JoinServerAsync();

        var lanBar = new Panel { Dock = DockStyle.Top, Height = 44, Padding = new Padding(0, 10, 0, 4) };
        lanBar.Controls.Add(new Label
        {
            Text = "Serveurs détectés sur le LAN :",
            Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
            Dock = DockStyle.Left,
            AutoSize = true
        });
        _scanBtn = MakeButton("🔍 Scanner le LAN", Color.FromArgb(51, 65, 85), 140, 30);
        _scanBtn.Dock = DockStyle.Right;
        _scanBtn.Click += async (_, _) => await ScanLanAsync();
        lanBar.Controls.Add(_scanBtn);

        _lanListPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = BgSubCard,
            AutoScroll = true,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(8)
        };
        _lanListPanel.Controls.Add(new Label
        {
            Text = "Cliquez sur « Scanner le LAN » ou saisissez l'IP de l'hébergeur ci-dessus.",
            ForeColor = TextMuted,
            AutoSize = true,
            Margin = new Padding(6)
        });

        card.Controls.Add(_lanListPanel);
        card.Controls.Add(lanBar);
        card.Controls.Add(joinBtn);
        card.Controls.Add(form);
        card.Controls.Add(title);
        return card;
    }

    // =========================================================================
    // VUE SALON (LOBBY)
    // =========================================================================

    private void ShowLobbyView()
    {
        ClearView();
        _currentView = "lobby";

        var layout = new TableLayoutPanel
        {
            Dock = DockStyle.Fill,
            ColumnCount = 1,
            RowCount = 2
        };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _rootPanel.Controls.Add(layout);

        // Top bar
        var top = MakeCardPanel();
        top.Dock = DockStyle.Fill;
        top.Padding = new Padding(16, 8, 16, 8);
        top.Margin = new Padding(0, 0, 0, 10);

        var title = new Label
        {
            Text = IsHost ? "🏠 Salon d'attente (Hébergeur TCP)" : "🏠 Salon d'attente (Client TCP)",
            Font = new Font("Segoe UI", 14f, FontStyle.Bold),
            Dock = DockStyle.Left,
            AutoSize = true
        };
        top.Controls.Add(title);

        if (_server is not null)
        {
            var ips = ProtocolHelper.GetLocalIPv4Addresses();
            var primaryIp = ips.FirstOrDefault(i => !i.StartsWith("127.")) ?? "127.0.0.1";
            var endpointText = $"{primaryIp}:{_server.Port}";

            var copyBtn = MakeButton($"📋 Copier {endpointText}", Color.FromArgb(51, 65, 85), 200, 32);
            copyBtn.Dock = DockStyle.Left;
            copyBtn.Margin = new Padding(16, 0, 0, 0);
            copyBtn.Click += (_, _) =>
            {
                Clipboard.SetText(endpointText);
                AppendLog($"[Système] Adresse copiée : {endpointText}");
            };
            top.Controls.Add(copyBtn);
            copyBtn.BringToFront();
        }

        var leaveBtn = MakeButton("Quitter", AccentRed, 100, 34);
        leaveBtn.Dock = DockStyle.Right;
        leaveBtn.Click += (_, _) => LeaveSession();
        top.Controls.Add(leaveBtn);
        layout.Controls.Add(top, 0, 0);

        // Body
        var body = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 58));
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 42));
        layout.Controls.Add(body, 0, 1);

        // Left: players + host controls
        var left = MakeCardPanel();
        left.Dock = DockStyle.Fill;
        left.Margin = new Padding(0, 0, 8, 0);
        left.Padding = new Padding(16);

        var leftTitle = new Label
        {
            Text = "👥 Joueurs connectés",
            Font = new Font("Segoe UI", 12.5f, FontStyle.Bold),
            Dock = DockStyle.Top,
            Height = 30
        };
        _lobbyRulesLabel = new Label
        {
            ForeColor = TextMuted,
            Dock = DockStyle.Top,
            Height = 42
        };

        _lobbyPlayersPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = BgSubCard,
            AutoScroll = true,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(8)
        };

        if (IsHost)
        {
            var ctrlPanel = new Panel { Dock = DockStyle.Bottom, Height = 96, Padding = new Padding(0, 8, 0, 0) };
            var botRow = new TableLayoutPanel { Dock = DockStyle.Top, Height = 38, ColumnCount = 2, RowCount = 1 };
            botRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
            botRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

            var botDichoBtn = MakeButton("🤖 + Bot Dichotomie", Color.FromArgb(79, 70, 229), 150, 34);
            botDichoBtn.Dock = DockStyle.Fill;
            botDichoBtn.Margin = new Padding(0, 0, 4, 0);
            botDichoBtn.Click += async (_, _) => await SendAddBotAsync("Binary");

            var botRandBtn = MakeButton("🎲 + Bot Aléatoire", AccentPurple, 150, 34);
            botRandBtn.Dock = DockStyle.Fill;
            botRandBtn.Margin = new Padding(4, 0, 0, 0);
            botRandBtn.Click += async (_, _) => await SendAddBotAsync("Random");

            botRow.Controls.Add(botDichoBtn, 0, 0);
            botRow.Controls.Add(botRandBtn, 1, 0);

            _startGameBtn = MakeButton("▶️ Lancer la partie", AccentGreen, 200, 42);
            _startGameBtn.Dock = DockStyle.Bottom;
            _startGameBtn.Font = new Font("Segoe UI", 11f, FontStyle.Bold);
            _startGameBtn.Click += async (_, _) =>
            {
                if (_client is { IsConnected: true })
                    await _client.SendStartGameAsync();
            };

            ctrlPanel.Controls.Add(_startGameBtn);
            ctrlPanel.Controls.Add(botRow);
            left.Controls.Add(_lobbyPlayersPanel);
            left.Controls.Add(ctrlPanel);
        }
        else
        {
            var waitLbl = new Label
            {
                Text = "⏳ En attente que l'hébergeur lance la partie...",
                ForeColor = Color.FromArgb(251, 191, 36),
                Font = new Font("Segoe UI", 10.5f, FontStyle.Bold),
                Dock = DockStyle.Bottom,
                Height = 36,
                TextAlign = ContentAlignment.MiddleCenter
            };
            left.Controls.Add(_lobbyPlayersPanel);
            left.Controls.Add(waitLbl);
        }

        left.Controls.Add(_lobbyRulesLabel);
        left.Controls.Add(leftTitle);
        body.Controls.Add(left, 0, 0);

        // Right: Chat & Logs
        var right = BuildChatLogPanel("💬 Chat & Événements");
        right.Margin = new Padding(8, 0, 0, 0);
        body.Controls.Add(right, 1, 0);

        RefreshLobbyWidgets();
    }

    // =========================================================================
    // VUE ARÈNE DE JEU
    // =========================================================================

    private void ShowGameView()
    {
        ClearView();
        _currentView = "game";

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _rootPanel.Controls.Add(layout);

        // Top bar
        var top = MakeCardPanel();
        top.Dock = DockStyle.Fill;
        top.Padding = new Padding(16, 8, 16, 8);
        top.Margin = new Padding(0, 0, 0, 10);

        _roundBadge = new Label
        {
            Text = "Manche 1/3",
            Font = new Font("Segoe UI", 14f, FontStyle.Bold),
            Dock = DockStyle.Left,
            AutoSize = true
        };
        _modeBadge = new Label
        {
            Text = "",
            ForeColor = TextMuted,
            Dock = DockStyle.Left,
            AutoSize = true,
            Padding = new Padding(14, 4, 0, 0)
        };
        var leaveBtn = MakeButton("Quitter", AccentRed, 95, 34);
        leaveBtn.Dock = DockStyle.Right;
        leaveBtn.Click += (_, _) => LeaveSession();

        _timerLabel = new Label
        {
            Text = "",
            ForeColor = Color.FromArgb(251, 191, 36),
            Font = new Font("Segoe UI", 12f, FontStyle.Bold),
            Dock = DockStyle.Right,
            AutoSize = true,
            Padding = new Padding(0, 4, 16, 0)
        };

        top.Controls.Add(_modeBadge);
        top.Controls.Add(_roundBadge);
        top.Controls.Add(_timerLabel);
        top.Controls.Add(leaveBtn);
        layout.Controls.Add(top, 0, 0);

        // Main split: Arena (left) + Scoreboard & Log (right)
        var main = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1 };
        main.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 60));
        main.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 40));
        layout.Controls.Add(main, 0, 1);

        var arena = MakeCardPanel();
        arena.Dock = DockStyle.Fill;
        arena.Margin = new Padding(0, 0, 8, 0);
        arena.Padding = new Padding(18);

        _turnBanner = new Label
        {
            Text = "En attente...",
            Font = new Font("Segoe UI", 13.5f, FontStyle.Bold),
            BackColor = BgSubCard,
            ForeColor = TextPrimary,
            Dock = DockStyle.Top,
            Height = 48,
            TextAlign = ContentAlignment.MiddleCenter
        };

        // MIN / MAX numeric boxes
        var boundsRow = new TableLayoutPanel
        {
            Dock = DockStyle.Top,
            Height = 82,
            ColumnCount = 2,
            RowCount = 1,
            BackColor = BgSubCard,
            Margin = new Padding(0, 10, 0, 8)
        };
        boundsRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        boundsRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));

        _minValueLabel = new Label
        {
            Text = "MIN\n1",
            Font = new Font("Segoe UI", 15f, FontStyle.Bold),
            ForeColor = Color.FromArgb(56, 189, 248),
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter
        };
        _maxValueLabel = new Label
        {
            Text = "MAX\n100",
            Font = new Font("Segoe UI", 15f, FontStyle.Bold),
            ForeColor = Color.FromArgb(245, 158, 11),
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleCenter
        };
        boundsRow.Controls.Add(_minValueLabel, 0, 0);
        boundsRow.Controls.Add(_maxValueLabel, 1, 0);

        _rangeBar = new RangeBarControl { Dock = DockStyle.Top };

        _feedbackLabel = new Label
        {
            Text = "Proposez un nombre dans l'intervalle affiché ci-dessus.",
            Font = new Font("Segoe UI", 10.5f),
            ForeColor = Color.FromArgb(226, 232, 240),
            Dock = DockStyle.Top,
            Height = 48,
            TextAlign = ContentAlignment.MiddleCenter
        };

        // Input row
        var inputRow = new TableLayoutPanel { Dock = DockStyle.Top, Height = 46, ColumnCount = 3, RowCount = 1 };
        inputRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        inputRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 105));
        inputRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 125));

        _guessBox = new TextBox
        {
            Dock = DockStyle.Fill,
            BackColor = BgSubCard,
            ForeColor = TextPrimary,
            Font = new Font("Segoe UI", 13.5f),
            BorderStyle = BorderStyle.FixedSingle
        };
        _guessBox.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                await SubmitGuessAsync();
            }
        };

        _midBtn = MakeButton("Milieu", Color.FromArgb(51, 65, 85), 96, 40);
        _midBtn.Dock = DockStyle.Fill;
        _midBtn.Margin = new Padding(8, 0, 8, 0);
        _midBtn.Click += (_, _) =>
        {
            var mid = (_gameState.CurrentMin + _gameState.CurrentMax) / 2;
            _guessBox.Text = mid.ToString();
            _guessBox.Focus();
        };

        _guessBtn = MakeButton("Valider", AccentGreen, 115, 40);
        _guessBtn.Dock = DockStyle.Fill;
        _guessBtn.Font = new Font("Segoe UI", 10.5f, FontStyle.Bold);
        _guessBtn.Click += async (_, _) => await SubmitGuessAsync();

        inputRow.Controls.Add(_guessBox, 0, 0);
        inputRow.Controls.Add(_midBtn, 1, 0);
        inputRow.Controls.Add(_guessBtn, 2, 0);

        // End of round/match panel
        _roundActionPanel = new Panel
        {
            Dock = DockStyle.Top,
            Height = 104,
            BackColor = BgSubCard,
            Padding = new Padding(12),
            Visible = false
        };
        _roundActionLabel = new Label
        {
            Dock = DockStyle.Top,
            Height = 42,
            TextAlign = ContentAlignment.MiddleCenter,
            Font = new Font("Segoe UI", 10f, FontStyle.Bold)
        };
        _roundActionBtn = MakeButton("▶️ Manche suivante", AccentBlue, 220, 38);
        _roundActionBtn.Dock = DockStyle.Bottom;
        _roundActionBtn.Click += async (_, _) =>
        {
            if (_client is not { IsConnected: true }) return;
            if (_gameState.Status == "round_over")
                await _client.SendNextRoundAsync();
            else if (_gameState.Status == "match_over")
                await _client.SendStartGameAsync();
        };
        _roundActionPanel.Controls.Add(_roundActionBtn);
        _roundActionPanel.Controls.Add(_roundActionLabel);

        // WinForms DockStyle.Top stacks bottom-up in Controls order
        arena.Controls.Add(_roundActionPanel);
        arena.Controls.Add(inputRow);
        arena.Controls.Add(_feedbackLabel);
        arena.Controls.Add(_rangeBar);
        arena.Controls.Add(boundsRow);
        arena.Controls.Add(_turnBanner);
        main.Controls.Add(arena, 0, 0);

        // Right column: Scoreboard + Log/Chat
        var side = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        side.Margin = new Padding(8, 0, 0, 0);
        side.RowStyles.Add(new RowStyle(SizeType.Absolute, 210));
        side.RowStyles.Add(new RowStyle(SizeType.Percent, 100));

        var scoreCard = MakeCardPanel();
        scoreCard.Dock = DockStyle.Fill;
        scoreCard.Margin = new Padding(0, 0, 0, 8);
        scoreCard.Padding = new Padding(14);
        var scoreTitle = new Label
        {
            Text = "🏆 Scoreboard",
            Font = new Font("Segoe UI", 11.5f, FontStyle.Bold),
            Dock = DockStyle.Top,
            Height = 28
        };
        _scoreboardPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = BgSubCard,
            AutoScroll = true,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(6)
        };
        scoreCard.Controls.Add(_scoreboardPanel);
        scoreCard.Controls.Add(scoreTitle);

        var chatCard = BuildChatLogPanel("📜 Journal des coups & Chat");
        side.Controls.Add(scoreCard, 0, 0);
        side.Controls.Add(chatCard, 0, 1);
        main.Controls.Add(side, 1, 0);

        RefreshGameWidgets();
    }

    // =========================================================================
    // VUE HISTORIQUE & CLASSEMENT JSON
    // =========================================================================

    private void ShowHistoryView()
    {
        ClearView();
        _currentView = "history";

        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 2 };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 58));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        _rootPanel.Controls.Add(layout);

        var top = MakeCardPanel();
        top.Dock = DockStyle.Fill;
        top.Padding = new Padding(16, 8, 16, 8);
        top.Margin = new Padding(0, 0, 0, 10);
        top.Controls.Add(new Label
        {
            Text = "📊 Historique des parties JSON & Classement global",
            Font = new Font("Segoe UI", 14f, FontStyle.Bold),
            Dock = DockStyle.Left,
            AutoSize = true
        });
        var backBtn = MakeButton("← Retour", AccentBlue, 110, 34);
        backBtn.Dock = DockStyle.Right;
        backBtn.Click += (_, _) => ShowHomeView();
        top.Controls.Add(backBtn);
        layout.Controls.Add(top, 0, 0);

        var tabs = new TabControl { Dock = DockStyle.Fill };
        var tabGames = new TabPage("Parties sauvegardées (JSON)") { BackColor = BgWindow, ForeColor = TextPrimary };
        var tabBoard = new TabPage("Classement global") { BackColor = BgWindow, ForeColor = TextPrimary };
        tabs.TabPages.Add(tabGames);
        tabs.TabPages.Add(tabBoard);
        layout.Controls.Add(tabs, 0, 1);

        // Onglet Parties JSON
        var split = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Padding = new Padding(8) };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 38));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 62));
        tabGames.Controls.Add(split);

        var listPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = BgCard,
            AutoScroll = true,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(8)
        };
        var detailBox = new RichTextBox
        {
            Dock = DockStyle.Fill,
            BackColor = BgCard,
            ForeColor = TextPrimary,
            ReadOnly = true,
            BorderStyle = BorderStyle.None,
            Font = new Font("Consolas", 10f)
        };
        split.Controls.Add(listPanel, 0, 0);
        split.Controls.Add(detailBox, 1, 0);

        var history = _storage.LoadHistory();
        if (history.Count == 0)
        {
            listPanel.Controls.Add(new Label
            {
                Text = "Aucune partie sauvegardée.\nHébergez une partie pour générer les fichiers JSON.",
                ForeColor = TextMuted,
                AutoSize = true,
                Margin = new Padding(10)
            });
        }
        else
        {
            foreach (var item in history)
            {
                var winners = item.Winners.Count > 0 ? string.Join(", ", item.Winners.Select(w => w.Name)) : "-";
                var btn = MakeButton(
                    $"Session {item.SessionId} — {winners} ({item.PlayerCount}j, {item.MoveCount} coups)",
                    BgSubCard,
                    360,
                    42);
                btn.TextAlign = ContentAlignment.MiddleLeft;
                btn.Margin = new Padding(4);
                var filePath = item.File;
                btn.Click += (_, _) =>
                {
                    var session = _storage.LoadSession(filePath);
                    if (session is null)
                    {
                        detailBox.Text = "Impossible de lire ce fichier JSON.";
                        return;
                    }
                    var sb = new StringBuilder();
                    var winStr = session.Winners.Count > 0
                        ? string.Join(", ", session.Winners.Select(w => $"{w.Name} ({w.Score} pts)"))
                        : "Aucun";
                    sb.AppendLine($"Session : {session.SessionId} | Durée : {session.DurationSeconds}s");
                    sb.AppendLine($"Gagnant(s) : {winStr}");
                    sb.AppendLine($"Bornes initiales : [{session.Config.InitialMin}, {session.Config.InitialMax}] | Mode : {session.Config.MoveMode.ToLabel()}");
                    sb.AppendLine($"Fichier JSON : {filePath}");
                    sb.AppendLine(new string('=', 66));
                    sb.AppendLine();
                    foreach (var m in session.Moves)
                    {
                        var gStr = m.Guess.HasValue ? m.Guess.Value.ToString() : "TIMEOUT";
                        sb.AppendLine(
                            $"M{m.RoundNumber} T{m.TurnNumber} | {m.PlayerName} -> {gStr} ({m.Outcome}) | " +
                            $"Bornes: [{m.BoundsBefore[0]},{m.BoundsBefore[1]}]->[{m.BoundsAfter[0]},{m.BoundsAfter[1]}] | " +
                            $"Secret: {m.SecretBefore}->{m.SecretAfter}");
                    }
                    detailBox.Text = sb.ToString();
                };
                listPanel.Controls.Add(btn);
            }
        }

        // Onglet Classement
        var boardPanel = new FlowLayoutPanel
        {
            Dock = DockStyle.Fill,
            BackColor = BgCard,
            AutoScroll = true,
            FlowDirection = FlowDirection.TopDown,
            WrapContents = false,
            Padding = new Padding(12)
        };
        tabBoard.Controls.Add(boardPanel);

        var leaderboard = _storage.LoadLeaderboard();
        if (leaderboard.Count == 0)
        {
            boardPanel.Controls.Add(new Label
            {
                Text = "Aucun joueur classé pour le moment.",
                ForeColor = TextMuted,
                AutoSize = true,
                Margin = new Padding(10)
            });
        }
        else
        {
            for (var i = 0; i < leaderboard.Count; i++)
            {
                var e = leaderboard[i];
                var icon = e.IsBot ? "🤖" : "👤";
                boardPanel.Controls.Add(new Label
                {
                    Text = $"#{i + 1}  {icon} {e.Name}   —   Matchs gagnés : {e.MatchesWon}/{e.MatchesPlayed}   |   Manches : {e.RoundsWon}   |   Score total : {e.TotalScore} (Record : {e.BestScore})",
                    BackColor = BgSubCard,
                    ForeColor = TextPrimary,
                    Width = 960,
                    Height = 38,
                    Padding = new Padding(12, 0, 0, 0),
                    TextAlign = ContentAlignment.MiddleLeft,
                    Margin = new Padding(4)
                });
            }
        }
    }

    // =========================================================================
    // LOGIQUE RÉSEAU & MISE À JOUR UI
    // =========================================================================

    private async Task StartHostingAsync()
    {
        GameConfig cfg;
        int port;
        try
        {
            port = int.Parse(_hostPortBox.Text.Trim());
            var selectedMode = (MoveMode)_moveModeCombo.SelectedIndex;
            cfg = new GameConfig
            {
                InitialMin = int.Parse(_initMinBox.Text.Trim()),
                InitialMax = int.Parse(_initMaxBox.Text.Trim()),
                MoveMode = selectedMode,
                ShiftStep = int.Parse(_shiftStepBox.Text.Trim()),
                MaxRounds = int.Parse(_roundsBox.Text.Trim()),
                TurnTimeoutSeconds = int.Parse(_timeoutBox.Text.Trim())
            };
            cfg.Validate();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, ex.Message, "Paramètres invalides", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var hostName = string.IsNullOrWhiteSpace(_hostNameBox.Text) ? "Hôte" : _hostNameBox.Text.Trim();
        var server = new GuessTcpServer("0.0.0.0", port, cfg, _storage, hostName);
        int activePort;
        try
        {
            activePort = server.Start();
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Impossible de démarrer le serveur TCP sur le port {port} :\n{ex.Message}", "Erreur TCP", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        var client = new GuessTcpClient();
        try
        {
            await client.ConnectAsync("127.0.0.1", activePort, hostName, server.HostToken);
        }
        catch (Exception ex)
        {
            server.Stop();
            MessageBox.Show(this, $"Connexion locale impossible : {ex.Message}", "Erreur", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        _server = server;
        _client = client;
        _gameState = new PublicGameState();
        ShowLobbyView();
    }

    private async Task JoinServerAsync()
    {
        var ip = _clientIpBox.Text.Trim();
        var name = string.IsNullOrWhiteSpace(_clientNameBox.Text) ? "Joueur" : _clientNameBox.Text.Trim();
        if (!int.TryParse(_clientPortBox.Text.Trim(), out var port))
        {
            MessageBox.Show(this, "Veuillez saisir un port TCP valide.", "Port invalide", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }

        var client = new GuessTcpClient();
        try
        {
            await client.ConnectAsync(ip, port, name);
        }
        catch (Exception ex)
        {
            MessageBox.Show(this, $"Connexion TCP impossible vers {ip}:{port}\n{ex.Message}", "Erreur TCP", MessageBoxButtons.OK, MessageBoxIcon.Error);
            return;
        }

        _server = null;
        _client = client;
        _gameState = new PublicGameState();
        ShowLobbyView();
    }

    private async Task ScanLanAsync()
    {
        _scanBtn.Enabled = false;
        _scanBtn.Text = "Scan...";
        try
        {
            var found = await GuessTcpClient.DiscoverLanServersAsync();
            _lanListPanel.Controls.Clear();
            if (found.Count == 0)
            {
                _lanListPanel.Controls.Add(new Label
                {
                    Text = "Aucun serveur détecté sur le LAN. Saisissez l'IP manuellement.",
                    ForeColor = TextMuted,
                    AutoSize = true,
                    Margin = new Padding(6)
                });
                return;
            }

            foreach (var srv in found)
            {
                var btn = MakeButton(
                    $"🖥️ {srv.HostName} — {srv.Ip}:{srv.TcpPort} ({srv.Players}/{srv.MaxPlayers} joueurs, {srv.Status})",
                    BgCard,
                    430,
                    36);
                btn.TextAlign = ContentAlignment.MiddleLeft;
                btn.Margin = new Padding(4);
                btn.Click += (_, _) =>
                {
                    _clientIpBox.Text = srv.Ip;
                    _clientPortBox.Text = srv.TcpPort.ToString();
                };
                _lanListPanel.Controls.Add(btn);
            }
        }
        finally
        {
            if (!_scanBtn.IsDisposed)
            {
                _scanBtn.Enabled = true;
                _scanBtn.Text = "🔍 Scanner le LAN";
            }
        }
    }

    private async Task SendAddBotAsync(string strategy)
    {
        if (_client is { IsConnected: true })
            await _client.SendAddBotAsync(strategy);
    }

    private async Task SubmitGuessAsync()
    {
        if (_client is not { IsConnected: true }) return;
        if (!int.TryParse(_guessBox.Text.Trim(), out var guess))
        {
            MessageBox.Show(this, "Veuillez entrer un nombre entier valide.", "Saisie invalide", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            return;
        }
        _guessBox.Clear();
        await _client.SendGuessAsync(guess);
    }

    private void LeaveSession()
    {
        CleanupNetwork();
        _gameState = new PublicGameState();
        _turnDeadline = null;
        ShowHomeView();
    }

    private void CleanupNetwork()
    {
        _client?.Disconnect();
        _client = null;
        _server?.Stop();
        _server = null;
    }

    private void PollNetworkEvents()
    {
        if (_client is not null)
        {
            while (_client.Events.TryDequeue(out var ev))
                HandleNetworkEvent(ev);
        }

        if (_currentView == "game" && _gameState.Status == "playing" && _turnDeadline.HasValue)
        {
            var secs = Math.Max(0, (int)Math.Ceiling((_turnDeadline.Value - DateTimeOffset.UtcNow).TotalSeconds));
            _timerLabel.Text = $"⏱️ {secs}s";
        }
    }

    private void HandleNetworkEvent(NetworkEvent ev)
    {
        switch (ev.Type)
        {
            case MsgType.Welcome:
            {
                var state = ProtocolHelper.DeserializePayload<PublicGameState>(ev.Payload.GetProperty("state"));
                if (state is not null) _gameState = state;
                var pname = ev.Payload.TryGetProperty("playerName", out var p) ? p.GetString() : "";
                AppendLog($"[Système] Connecté en tant que {pname}.");
                RefreshLobbyWidgets();
                break;
            }
            case MsgType.GameState:
            {
                var state = ProtocolHelper.DeserializePayload<PublicGameState>(ev.Payload);
                if (state is null) return;
                _gameState = state;
                if (state.Status == "lobby")
                {
                    if (_currentView != "lobby") ShowLobbyView();
                    else RefreshLobbyWidgets();
                }
                else
                {
                    if (_currentView != "game") ShowGameView();
                    else RefreshGameWidgets();
                }
                break;
            }
            case MsgType.GuessResult:
            {
                var move = ProtocolHelper.DeserializePayload<PublicMoveInfo>(ev.Payload);
                if (move is null) return;
                var msg = move.Outcome switch
                {
                    "trouve" => $"🎯 {move.PlayerName} a TROUVÉ le nombre secret : {move.Guess} !",
                    "trop_petit" => $"⬆️ {move.PlayerName} a proposé {move.Guess} → Trop petit ! Bornes : [{move.BoundsAfter[0]}, {move.BoundsAfter[1]}] (le secret se déplace)",
                    "trop_grand" => $"⬇️ {move.PlayerName} a proposé {move.Guess} → Trop grand ! Bornes : [{move.BoundsAfter[0]}, {move.BoundsAfter[1]}] (le secret se déplace)",
                    "timeout" => $"⏰ Temps écoulé pour {move.PlayerName} ! Tour passé.",
                    _ => $"{move.PlayerName} : {move.Guess}"
                };
                AppendLog(msg);
                if (_currentView == "game")
                    _feedbackLabel.Text = msg;
                break;
            }
            case MsgType.RoundOver:
            {
                var round = ev.Payload.GetProperty("roundNumber").GetInt32();
                var winner = ev.Payload.GetProperty("winnerName").GetString();
                var num = ev.Payload.GetProperty("winningNumber").GetInt32();
                AppendLog($"🏆 Manche {round} remportée par {winner} (nombre : {num}) !");
                break;
            }
            case MsgType.MatchOver:
            {
                var winners = ev.Payload.TryGetProperty("winners", out var wEl)
                    ? string.Join(", ", wEl.EnumerateArray().Select(x => x.GetString()))
                    : "Aucun";
                AppendLog($"🏁 Fin du match ! Vainqueur(s) : {winners}");
                if (ev.Payload.TryGetProperty("savedJsonPath", out var jEl) && jEl.ValueKind == System.Text.Json.JsonValueKind.String)
                    AppendLog($"💾 Données JSON sauvegardées par l'hôte : {jEl.GetString()}");
                break;
            }
            case MsgType.ChatBroadcast:
            {
                var sender = ev.Payload.GetProperty("senderName").GetString();
                var text = ev.Payload.GetProperty("text").GetString();
                AppendLog($"💬 {sender} : {text}");
                break;
            }
            case MsgType.SystemNotice:
                AppendLog($"[Info] {ev.Payload.GetProperty("text").GetString()}");
                break;
            case MsgType.Error:
                MessageBox.Show(this, ev.Payload.GetProperty("message").GetString(), "Serveur", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                break;
            case MsgType.HostClosed:
            case "disconnected":
            {
                var reason = ev.Payload.TryGetProperty("reason", out var rEl) ? rEl.GetString() : "Déconnecté du serveur.";
                LeaveSession();
                MessageBox.Show(this, reason, "Déconnexion", MessageBoxButtons.OK, MessageBoxIcon.Information);
                break;
            }
        }
    }

    private void RefreshLobbyWidgets()
    {
        if (_currentView != "lobby") return;
        var cfg = _gameState.Config;
        _lobbyRulesLabel.Text =
            $"Bornes : [{cfg.InitialMin}, {cfg.InitialMax}]   •   Manches : {cfg.MaxRounds}   •   Chrono : {cfg.TurnTimeoutSeconds}s\n" +
            $"Déplacement : {cfg.MoveMode.ToLabel()}";

        _lobbyPlayersPanel.Controls.Clear();
        foreach (var p in _gameState.Players)
        {
            var row = new Panel
            {
                Width = Math.Max(320, _lobbyPlayersPanel.ClientSize.Width - 26),
                Height = 42,
                BackColor = BgCard,
                Margin = new Padding(0, 0, 0, 6),
                Padding = new Padding(10, 4, 10, 4)
            };
            var badge = p.IsHost ? "👑 Hôte" : (p.IsBot ? "🤖 IA" : "🌐 Client");
            row.Controls.Add(new Label
            {
                Text = $"{badge}  |  {p.Name}",
                Font = new Font("Segoe UI", 10f, FontStyle.Bold),
                Dock = DockStyle.Left,
                AutoSize = true,
                TextAlign = ContentAlignment.MiddleLeft
            });

            if (IsHost && !p.IsHost)
            {
                var kickBtn = MakeButton("Retirer", AccentRed, 75, 28);
                kickBtn.Dock = DockStyle.Right;
                var pid = p.PlayerId;
                kickBtn.Click += async (_, _) =>
                {
                    if (_client is { IsConnected: true })
                        await _client.SendRemovePlayerAsync(pid);
                };
                row.Controls.Add(kickBtn);
            }
            _lobbyPlayersPanel.Controls.Add(row);
        }

        if (_startGameBtn is not null)
        {
            var activeCount = _gameState.Players.Count(p => p.Connected);
            _startGameBtn.Enabled = activeCount >= 2;
        }
    }

    private void RefreshGameWidgets()
    {
        if (_currentView != "game") return;

        var cfg = _gameState.Config;
        _roundBadge.Text = $"Manche {_gameState.CurrentRound}/{cfg.MaxRounds}";
        _modeBadge.Text = cfg.MoveMode.ToLabel();

        if (_gameState.Status == "playing" && _gameState.TurnRemainingSeconds.HasValue)
        {
            _turnDeadline = DateTimeOffset.UtcNow.AddSeconds(_gameState.TurnRemainingSeconds.Value);
            _timerLabel.Text = $"⏱️ {Math.Ceiling(_gameState.TurnRemainingSeconds.Value)}s";
        }
        else
        {
            _turnDeadline = null;
            _timerLabel.Text = "";
        }

        _minValueLabel.Text = $"MIN\n{_gameState.CurrentMin}";
        _maxValueLabel.Text = $"MAX\n{_gameState.CurrentMax}";
        _rangeBar.UpdateRange(
            cfg.InitialMin,
            cfg.InitialMax,
            _gameState.CurrentMin,
            _gameState.CurrentMax,
            _gameState.RoundMoves,
            _gameState.SecretNumber);

        var myTurn = _gameState.Status == "playing" &&
                     _client is not null &&
                     _gameState.CurrentTurnPlayerId == _client.PlayerId;

        if (_gameState.Status == "playing")
        {
            _roundActionPanel.Visible = false;
            if (myTurn)
            {
                _turnBanner.Text = $"✨ C'est VOTRE tour ! Choisissez entre {_gameState.CurrentMin} et {_gameState.CurrentMax}";
                _turnBanner.BackColor = Color.FromArgb(6, 95, 70);
            }
            else
            {
                _turnBanner.Text = $"⏳ Tour de {_gameState.CurrentTurnPlayerName ?? "?"}...";
                _turnBanner.BackColor = BgSubCard;
            }
            _guessBox.Enabled = myTurn;
            _guessBtn.Enabled = myTurn;
            _midBtn.Enabled = myTurn;
            if (myTurn) _guessBox.Focus();
        }
        else
        {
            _guessBox.Enabled = false;
            _guessBtn.Enabled = false;
            _midBtn.Enabled = false;
            _roundActionPanel.Visible = true;

            if (_gameState.Status == "round_over")
            {
                _turnBanner.Text = $"🏆 Manche terminée ! Nombre trouvé : {_gameState.SecretNumber}";
                _turnBanner.BackColor = Color.FromArgb(146, 64, 14);
                _roundActionLabel.Text = IsHost
                    ? "Manche terminée ! Cliquez pour démarrer la manche suivante."
                    : "En attente que l'hébergeur lance la manche suivante.";
                _roundActionBtn.Text = "▶️ Manche suivante";
                _roundActionBtn.Enabled = IsHost;
            }
            else
            {
                _turnBanner.Text = $"🏁 Match terminé ! (Dernier secret : {_gameState.SecretNumber})";
                _turnBanner.BackColor = Color.FromArgb(29, 78, 216);
                var extra = string.IsNullOrWhiteSpace(_gameState.LastSavedPath)
                    ? ""
                    : $"\nJSON : {_gameState.LastSavedPath}";
                _roundActionLabel.Text = (IsHost ? "Match terminé !" : "Match terminé — en attente de l'hôte.") + extra;
                _roundActionBtn.Text = "🔄 Rejouer une partie";
                _roundActionBtn.Enabled = IsHost;
            }
        }

        _scoreboardPanel.Controls.Clear();
        var ordered = _gameState.Players
            .OrderByDescending(p => p.Score)
            .ThenByDescending(p => p.Wins)
            .ToList();

        foreach (var p in ordered)
        {
            var isTurn = _gameState.Status == "playing" && p.PlayerId == _gameState.CurrentTurnPlayerId;
            var row = new Panel
            {
                Width = Math.Max(260, _scoreboardPanel.ClientSize.Width - 22),
                Height = 36,
                BackColor = isTurn ? Color.FromArgb(6, 78, 59) : BgCard,
                Margin = new Padding(0, 0, 0, 5),
                Padding = new Padding(8, 2, 8, 2)
            };
            var icon = p.IsBot ? "🤖" : (p.IsHost ? "👑" : "👤");
            var offline = p.Connected ? "" : " (déco)";
            row.Controls.Add(new Label
            {
                Text = $"{icon} {p.Name}{offline}",
                Font = new Font("Segoe UI", 9.5f, isTurn ? FontStyle.Bold : FontStyle.Regular),
                Dock = DockStyle.Left,
                AutoSize = true,
                TextAlign = ContentAlignment.MiddleLeft
            });
            row.Controls.Add(new Label
            {
                Text = $"{p.Score} pts ({p.Wins} 🏆)",
                ForeColor = Color.FromArgb(251, 191, 36),
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                Dock = DockStyle.Right,
                AutoSize = true,
                TextAlign = ContentAlignment.MiddleRight
            });
            _scoreboardPanel.Controls.Add(row);
        }
    }

    // =========================================================================
    // HELPERS UI
    // =========================================================================

    private Panel BuildChatLogPanel(string heading)
    {
        var card = MakeCardPanel();
        card.Dock = DockStyle.Fill;
        card.Padding = new Padding(14);

        var title = new Label
        {
            Text = heading,
            Font = new Font("Segoe UI", 11.5f, FontStyle.Bold),
            Dock = DockStyle.Top,
            Height = 28
        };

        _logBox = new RichTextBox
        {
            Dock = DockStyle.Fill,
            BackColor = BgSubCard,
            ForeColor = TextPrimary,
            ReadOnly = true,
            BorderStyle = BorderStyle.None,
            Font = new Font("Segoe UI", 9.5f)
        };

        var chatBar = new TableLayoutPanel { Dock = DockStyle.Bottom, Height = 38, ColumnCount = 2, RowCount = 1, Padding = new Padding(0, 6, 0, 0) };
        chatBar.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        chatBar.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 92));

        _chatBox = new TextBox
        {
            Dock = DockStyle.Fill,
            BackColor = BgSubCard,
            ForeColor = TextPrimary,
            BorderStyle = BorderStyle.FixedSingle
        };
        _chatBox.KeyDown += async (_, e) =>
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                await SendChatAsync();
            }
        };

        var sendBtn = MakeButton("Envoyer", AccentBlue, 86, 30);
        sendBtn.Dock = DockStyle.Fill;
        sendBtn.Margin = new Padding(6, 0, 0, 0);
        sendBtn.Click += async (_, _) => await SendChatAsync();

        chatBar.Controls.Add(_chatBox, 0, 0);
        chatBar.Controls.Add(sendBtn, 1, 0);

        card.Controls.Add(_logBox);
        card.Controls.Add(chatBar);
        card.Controls.Add(title);
        return card;
    }

    private async Task SendChatAsync()
    {
        if (_client is not { IsConnected: true } || _chatBox is null) return;
        var text = _chatBox.Text.Trim();
        if (string.IsNullOrEmpty(text)) return;
        _chatBox.Clear();
        await _client.SendChatAsync(text);
    }

    private void AppendLog(string line)
    {
        if (_logBox is null || _logBox.IsDisposed) return;
        _logBox.AppendText(line + Environment.NewLine);
        _logBox.ScrollToCaret();
    }

    private static Panel MakeCardPanel() => new() { BackColor = BgCard };

    private static TextBox MakeTextBox(string initial) => new()
    {
        Text = initial,
        Dock = DockStyle.Fill,
        BackColor = BgSubCard,
        ForeColor = TextPrimary,
        BorderStyle = BorderStyle.FixedSingle
    };

    private static Button MakeButton(string text, Color bg, int width, int height)
    {
        var btn = new Button
        {
            Text = text,
            BackColor = bg,
            ForeColor = TextPrimary,
            FlatStyle = FlatStyle.Flat,
            Width = width,
            Height = height,
            Cursor = Cursors.Hand
        };
        btn.FlatAppearance.BorderSize = 0;
        return btn;
    }

    private static void AddFormRow(TableLayoutPanel table, int row, string label, Control input)
    {
        table.RowStyles.Add(new RowStyle(SizeType.Percent, 100f / table.RowCount));
        table.Controls.Add(new Label
        {
            Text = label,
            Dock = DockStyle.Fill,
            TextAlign = ContentAlignment.MiddleLeft
        }, 0, row);
        table.Controls.Add(input, 1, row);
    }
}
