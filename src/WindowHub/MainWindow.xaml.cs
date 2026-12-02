// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.IO;
using System.Text;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml.Input;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Windowing;
using Windows.Graphics;
using Windows.UI;
using Windows.Storage.Pickers;
using Windows.Storage;
using WinRT.Interop;

namespace WindowHub;

public sealed partial class MainWindow : Window
{

    private bool _loginBusy;
    private bool _checkingSavedSession;
    private bool _sessionVerified;
    private ChatGptSignIn _signIn = null!; // Initialized only after first-use acceptance.

    private ChatGptInference _inference = null!;

    private ChatStore? _exploreStore;
    private readonly List<ChatSession> _exploreSessions = new();
    private ChatSession? _activeExplore;
    private int _nextExploreNumber = 1;

    private int _exploreTopicGroup = Random.Shared.Next(ExploreStarterTopics.All.Length / 4);
    private bool _exploreStorageError;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _draftTimer;
    private readonly List<AvailableModel> _models = new();
    private bool _loadingModels;
    private string _themePreference = "system";
    private bool _darkTheme;
    private string _welcomeDraft = "";
    private Version? _publishedVersion;
    private readonly CancellationTokenSource _releaseCheckCancellation = new();
    private bool _windowClosed;
    private string? _modelIssue;
    // Per-chat scroll follows the newest turn until the user scrolls upwards.
    private sealed class ScrollMemory
    {
        public double Offset;
        public bool FollowBottom = true;
        public string? AnchorMessageId; // Explore: latest submitted user's question.
        public bool Restoring;
    }
    private readonly Dictionary<string, ScrollMemory> _scrollMemories = new();


    [DllImport("user32.dll")]
    private static extern short GetKeyState(int keyCode);


    public MainWindow()
    {
        InitializeComponent();
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppDragBar);
        AppWindow.TitleBar.PreferredHeightOption = TitleBarHeightOption.Tall;
        Title = App.DisplayTitle;
        SignInTitleText.Text = App.DisplayTitle;
        NativeTitleText.Text = App.DisplayTitle;
        AppWindow.Resize(new SizeInt32(1240, 790));
        var iconPath = Path.Combine(AppContext.BaseDirectory, "Assets", "WindowHub-v0.1.5.ico");
        if (File.Exists(iconPath)) AppWindow.SetIcon(iconPath);
        _draftTimer = DispatcherQueue.CreateTimer();
        _draftTimer.IsRepeating = false;
        _draftTimer.Interval = TimeSpan.FromMilliseconds(800);
        _draftTimer.Tick += (_, _) => SaveState();
        Closed += (_, _) =>
        {
            _windowClosed = true;
            _releaseCheckCancellation.Cancel();
            _releaseTimer?.Stop();
            _draftTimer?.Stop();
            SaveState();
        };
        RootHost.Loaded += async (_, _) => { ApplyCaptionColors(); OutlineControls(RootHost); await ShowPlanNoticeAsync(); };
        Activated += (_, _) => ApplyCaptionColors();
        RootHost.ActualThemeChanged += (_, _) =>
        {
            if (_themePreference == "system")
            {
                _darkTheme = RootHost.ActualTheme == ElementTheme.Dark;
                RootHost.Background = ColorBrush(243, 246, 250);
                SignInPage.Background = ColorBrush(243, 246, 250);
                SignInCard.Background = ColorBrush(255, 255, 255);
                FirstUseCard.Background = ColorBrush(255, 255, 255);
                ApplySignInOutlines();
                ApplyCaptionColors();
                Render();
            }
        };
        ApplyTheme();
        ApplyLanguage();
        if (LocalExploreState.IsAccepted())
            BeginAcceptedWorkspace();
        else
            ShowFirstUse();
    }

    private void BeginAcceptedWorkspace()
    {
        if (_workspaceStarted) return;
        _workspaceStarted = true;
        var gateLanguage = UiLanguage.Current;
        var gateTheme = _themePreference;
        _signIn = new ChatGptSignIn();
        _inference = new ChatGptInference(_signIn);
        TryOpenExploreStore();
        if (_gateLanguageChosen) UiLanguage.Set(gateLanguage);
        if (_gateThemeChosen) _themePreference = gateTheme;
        FirstUsePage.Visibility = Visibility.Collapsed;
        SignInPage.Visibility = Visibility.Visible;
        if (_gateLanguageChosen || _gateThemeChosen) SaveState();
        _releaseState = LocalExploreState.LoadRelease();
        _publishedVersion = _releaseState.Latest;
        ApplyTheme();
        ApplyLanguage();
        Render();
        _checkingSavedSession = _signIn.HasAccount;
        UpdateConnectionUi();
        if (_checkingSavedSession)
        {
            LoginFeedback.Text = UiLanguage.T("Kaydedilmiş ChatGPT oturumu kontrol ediliyor...");
            _ = ResumeSavedSessionAsync();
        }
        StartReleaseSchedule();
    }

    private void TryOpenExploreStore()
    {
        if (_exploreStore is not null) return;
        try
        {
            var local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            var source = Path.Combine(local, "WindowHub", "explore.db");
            var target = Path.Combine(local, "WindowHubExplore", "explore.db");
            ExploreMigration.CopyIfNeeded(source, target);
            var store = new ChatStore("explore.db");
            var saved = store.Load();
            _exploreSessions.Clear();
            _themePreference = saved.Theme is "dark" or "light" ? saved.Theme : "system";
            UiLanguage.Set(UiLanguage.Resolve(saved.UiLanguage, System.Globalization.CultureInfo.CurrentUICulture.Name));
            RestoreExploreState(saved);
            _exploreStore = store; // Only enable writes after a successful load.
            _exploreStorageError = false;
        }
        catch (Exception)
        {
            _exploreSessions.Clear();
            _activeExplore = null;
            _exploreStorageError = true;
            // No empty database or overwrite after a failed migration.
        }
    }

    private void ToggleHome_Click(object sender, RoutedEventArgs e)
    {
        if (!_workspaceStarted) return;
        if (ExploreRoot.Visibility != Visibility.Visible)
        {
            ShowExploreWorkspace();
            return;
        }
        SaveState();
        UpdateConnectionUi(preserveFeedback: !_sessionVerified && !_checkingSavedSession);
        ExploreRoot.Visibility = Visibility.Collapsed;
        SignInPage.Visibility = Visibility.Visible;
        RefreshReleaseUi();
    }

    private void UpdateHomeNavigation()
    {
        HomeButton.Visibility = _workspaceStarted ? Visibility.Visible : Visibility.Collapsed;
        var showingExplore = ExploreRoot.Visibility == Visibility.Visible;
        HomeGlyph.Glyph = showingExplore ? "\uE80F" : "\uE8BD";
        HomeLabel.Text = UiLanguage.T(showingExplore ? "Giriş Ekranı" : "Sohbetlere Dön");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(HomeButton, HomeLabel.Text);
        ToolTipService.SetToolTip(HomeButton, HomeLabel.Text);
    }

    private void ShowExploreWorkspace()
    {
        if (!_workspaceStarted) return;
        SignInPage.Visibility = Visibility.Collapsed;
        ExploreRoot.Visibility = Visibility.Visible;
        RenderExplore();
    }


    private async System.Threading.Tasks.Task ResumeSavedSessionAsync()
    {
        try
        {
            if (await _signIn.RefreshIfNeededAsync())
            {
                _sessionVerified = true;
                UpdateConnectionUi();
                ShowExploreWorkspace();
                _ = LoadModelsAsync();
            }
            else
            {
                _sessionVerified = false;
                LoginFeedback.Text = UiLanguage.T("Oturum yenilenemedi. ChatGPT ile yeniden giriş yapın.");
            }
        }
        catch (Exception)
        {
            _sessionVerified = false;
            LoginFeedback.Text = UiLanguage.T("Oturum doğrulanamadı. ChatGPT ile yeniden giriş yapın.");
        }
        finally
        {
            _checkingSavedSession = false;
            UpdateConnectionUi(preserveFeedback: !_sessionVerified);
        }
        await ShowPlanNoticeAsync();
    }

    private async void ChatGptLogin_Click(object sender, RoutedEventArgs e)
    {
        if (_loginBusy || _checkingSavedSession || _sessionVerified)
            return;
        _loginBusy = true;
        LoginButton.IsEnabled = false;
        LoginFeedback.Text = UiLanguage.T("Tarayıcıda ChatGPT girişini tamamlayın...");
        try
        {
            var status = await _signIn.SignInAsync();
            _accountGeneration++;
            _usageLimitReached = false;
            _sessionVerified = true;
            UpdateConnectionUi();
            LoginFeedback.Text = UiLanguage.Diagnostic(status);
            ShowExploreWorkspace();
            _inference.ResetModels();
            _models.Clear();
            _ = LoadModelsAsync();
        }
        catch (OperationCanceledException)
        {
            LoginFeedback.Text = UiLanguage.T("Giriş zaman aşımına uğradı. Yeniden deneyebilirsiniz.");
        }
        catch (SignInException ex)
        {
            LoginFeedback.Text = UiLanguage.Diagnostic(ex.Message);
        }
        catch (Exception)
        {
            // Never surface exceptions that could include OAuth parameters or tokens.
            LoginFeedback.Text = UiLanguage.T("Giriş tamamlanamadı. İnternet bağlantısını kontrol edip tekrar deneyin.");
        }
        finally
        {
            _loginBusy = false;
            UpdateConnectionUi(preserveFeedback: true);
        }
        await ShowPlanNoticeAsync();
    }

    private async void ChatGptSignOut_Click(object sender, RoutedEventArgs e)
    {
        SignOutButton.IsEnabled = false;
        try
        {
            var confirmed = await _signIn.SignOutAsync();
            _accountGeneration++;
            _usageLimitReached = false;
            _sessionVerified = false;
            _inference.ResetModels();
            _models.Clear();
            UpdateConnectionUi();
            LoginFeedback.Text = confirmed
                ? UiLanguage.T("ChatGPT oturumu kapatıldı.")
                : UiLanguage.T("Yerel oturum kaldırıldı; uzak bağlantının sonlandırıldığı doğrulanamadı.");
        }
        catch (Exception)
        {
            LoginFeedback.Text = UiLanguage.T("Yerel oturum dosyası silinemedi; tekrar deneyin.");
        }
        finally
        {
            UpdateConnectionUi(preserveFeedback: true);
        }
    }

    private void UpdateConnectionUi(bool preserveFeedback = false)
    {
        if (!_workspaceStarted) return;
        var connected = _signIn.HasAccount && _sessionVerified;
        LoginButton.IsEnabled = !_loginBusy && !_checkingSavedSession && !connected;
        SignOutButton.Visibility = _signIn.HasAccount ? Visibility.Visible : Visibility.Collapsed;
        SignOutButton.IsEnabled = !_loginBusy && !_checkingSavedSession;
        StatusText.Text = _checkingSavedSession ? UiLanguage.T("ChatGPT oturumu kontrol ediliyor...")
            : connected ? (_signIn.HasPlanPermission ? UiLanguage.T("ChatGPT bağlı") :
                UiLanguage.T("Hesap bağlı · ChatGPT plan kullanım izni verilmedi"))
            : _signIn.HasAccount ? UiLanguage.T("ChatGPT oturumu doğrulanamadı · yeniden bağlan")
            : UiLanguage.Diagnostic(_signIn.ConnectionStatus);
        var showLimit = !_checkingSavedSession && connected && _signIn.HasPlanPermission && _usageLimitReached;
        StatusText.Visibility = showLimit ? Visibility.Collapsed : Visibility.Visible;
        UsageLimitLink.Visibility = showLimit ? Visibility.Visible : Visibility.Collapsed;
        UsageLimitLink.Content = UiLanguage.T("ChatGPT limitiniz doldu") + " ↗";
        UsageLimitLink.Foreground = new SolidColorBrush(_darkTheme
            ? Color.FromArgb(255, 255, 188, 100) : Color.FromArgb(255, 145, 78, 0));
        ToolTipService.SetToolTip(UsageLimitLink, UiLanguage.T("Kullanımı yönet"));
        if (!preserveFeedback)
            LoginFeedback.Text = StatusText.Text;
    }


    private ChatSession CreateExploreSession()
    {
        return new ChatSession(_nextExploreNumber++)
        {
            IsExplore = true,
            ModelSlug = "gpt-6-astra" // Never fall back to another model in Explore.
        };
    }

    private void RestoreExploreState(SavedWorkspace saved)
    {
        _nextExploreNumber = Math.Max(saved.NextNumber, 1);
        foreach (var item in saved.Sessions.OrderBy(s => s.Position))
        {
            var session = new ChatSession(item.Number)
            {
                IsExplore = true, Id = item.Id, Nickname = item.Nickname,
                ModelSlug = "gpt-6-astra", Draft = item.Draft,
                Summary = saved.Continuity.GetValueOrDefault("continuity:summary:" + item.Id, ""),
                SummaryThroughId = saved.Continuity.GetValueOrDefault("continuity:through:" + item.Id, "")
            };
            foreach (var message in item.Messages)
                session.Messages.Add(new Message(message.Id, message.Role, message.Text));
            if (item.Pending)
                session.Messages.Add(new Message("WindowHub (durum)",
                    "Önceki araştırma isteği tamamlanmadan uygulama kapanmıştı. Otomatik tekrar gönderilmedi."));
            _exploreSessions.Add(session);
            if (item.Visible) _activeExplore = session;
            _nextExploreNumber = Math.Max(_nextExploreNumber, item.Number + 1);
        }
        // Preserve existing research in explore.db, but never select one
        // automatically after restarting: the welcome screen opens first.
        _activeExplore = null;
    }

    private void SaveState() => SaveExploreState();

    private void SaveExploreState()
    {
        if (_exploreStore is null) return;
        try
        {
            var saved = new SavedWorkspace { Layout = 1, NextNumber = _nextExploreNumber, Theme = _themePreference, LastWorkspace = "explore", UiLanguage = UiLanguage.Current };
            for (var i = 0; i < _exploreSessions.Count; i++)
                AddSession(saved, _exploreSessions[i],
                    ReferenceEquals(_exploreSessions[i], _activeExplore), i);
            _exploreStore.Save(saved);
            _exploreStorageError = false;
        }
        catch (Exception)
        {
            _exploreStorageError = true;
        }
    }

    private static void AddSession(SavedWorkspace saved, ChatSession chat, bool visible, int index)
    {
        var item = new SavedSession
        {
            Id = chat.Id, Number = chat.Number, Nickname = chat.Nickname,
            Model = chat.ModelSlug, Draft = chat.Draft,
            Visible = visible, Position = index, Pending = chat.IsSending
        };
        foreach (var message in chat.Messages)
            item.Messages.Add(new SavedMessage(message.Id, message.Role, message.Text));
        if (chat.Summary.Length > 0)
        {
            saved.Continuity["continuity:summary:" + chat.Id] = chat.Summary;
            saved.Continuity["continuity:through:" + chat.Id] = chat.SummaryThroughId;
        }
        saved.Sessions.Add(item);
    }

    private async Task LoadModelsAsync()
    {
        if (_loadingModels || !_signIn.HasAccount || !_sessionVerified) return;
        _loadingModels = true;
        try
        {
            var models = await _inference.ListModelsAsync();
            _models.Clear();
            _models.AddRange(models.Where(m => m.Slug.Equals("gpt-6-astra", StringComparison.OrdinalIgnoreCase)));
            _modelIssue = _models.Count == 0 ? "GPT-6-Astra bu hesapta listelenmiyor. Explore başka modele geçmez." : null;
            foreach (var research in _exploreSessions)
                research.ModelSlug = "gpt-6-astra";
        }
        catch (Exception)
        {
            _models.Clear();
            _modelIssue = "Model listesi alınamadı. Girişinizi veya ağ bağlantısını kontrol edin.";
        }
        finally { _loadingModels = false; Render(); }
    }


    private SolidColorBrush ColorBrush(byte r, byte g, byte b)
    {
        if (_darkTheme)
        {
            if (r == 243 && g == 246 && b == 250) return new(Color.FromArgb(255, 23, 29, 39));
            if (r == 255 && g == 255 && b == 255) return new(Color.FromArgb(255, 32, 39, 50));
            if (r == 208 && g == 219 && b == 233) return new(Color.FromArgb(255, 80, 90, 108));
            if (r == 23 && g == 92 && b == 165) return new(Color.FromArgb(255, 136, 199, 255));
            if (r == 36 && g == 49 && b == 67) return new(Color.FromArgb(255, 228, 234, 243));
            return new(Color.FromArgb(255, 169, 187, 208));
        }
        return new(Color.FromArgb(255, r, g, b));
    }

    // Literal theme colors avoid the general dark ColorBrush fallback.
    // Native Button visual states own the interaction; no competing pointer handlers.
    private static SolidColorBrush ExploreLiteralBrush(byte r, byte g, byte b)
        => new(Color.FromArgb(255, r, g, b));

    private static void ApplyDarkExploreButtonPalette(Button button,
        SolidColorBrush normal, SolidColorBrush normalInk, SolidColorBrush hover,
        SolidColorBrush hoverInk, SolidColorBrush pressed, SolidColorBrush border)
    {
        button.Background = normal;
        button.Foreground = normalInk;
        button.BorderBrush = border;
        button.Resources["ButtonBackground"] = normal;
        button.Resources["ButtonForeground"] = normalInk;
        button.Resources["ButtonBorderBrush"] = border;
        button.Resources["ButtonBackgroundPointerOver"] = hover;
        button.Resources["ButtonForegroundPointerOver"] = hoverInk;
        button.Resources["ButtonBorderBrushPointerOver"] = border;
        button.Resources["ButtonBackgroundPressed"] = pressed;
        button.Resources["ButtonForegroundPressed"] = hoverInk;
        button.Resources["ButtonBorderBrushPressed"] = border;
    }

    // Consistent four-sided outlines for all actionable controls and the composer,
    // including those created dynamically by each chat panel.
    private void OutlineControls(DependencyObject node, bool inSignIn = false)
    {
        // Keep the two pastel topic accents and primary action intact.
        if (node is FrameworkElement { Tag: "ExploreAccent" or "ExploreNewResearch" or "ExploreDarkTopic" }) return;
        // Match the stronger login outline in every theme and interaction state.
        var signInControl = inSignIn || ReferenceEquals(node, SignInCard);
        if (node.GetType() == typeof(Button) || node is DropDownButton ||
            node is ComboBox || node is TextBox || (signInControl && node is PasswordBox))
        {
            var control = (Control)node;
            control.BorderThickness = new Thickness(1);
            control.BorderBrush = signInControl
                ? SignInOutlineBrush()
                : (_darkTheme
                    ? new SolidColorBrush(Color.FromArgb(255, 112, 127, 147))
                    : new SolidColorBrush(Color.FromArgb(255, 166, 174, 185)));
        }
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            OutlineControls(VisualTreeHelper.GetChild(node, i), signInControl);
    }

    private SolidColorBrush SignInOutlineBrush() => new(_darkTheme
        ? Color.FromArgb(255, 148, 163, 184)
        : Color.FromArgb(255, 119, 135, 153));

    private void ApplySignInOutlines()
    {
        var stroke = SignInOutlineBrush();
        SignInCard.BorderBrush = stroke;
        ConnectionCard.BorderBrush = stroke;
        foreach (var button in new[] { LoginButton, SignOutButton, AboutButton })
        {
            button.BorderThickness = new Thickness(1);
            button.BorderBrush = stroke;
            button.Resources["ButtonBorderBrush"] = stroke;
            button.Resources["ButtonBorderBrushPointerOver"] = stroke;
            button.Resources["ButtonBorderBrushPressed"] = stroke;
            button.Resources["ButtonBorderBrushDisabled"] = stroke;
        }
    }

    private void ApplyTheme()
    {
        RootHost.RequestedTheme = _themePreference switch
        {
            "dark" => ElementTheme.Dark,
            "light" => ElementTheme.Light,
            _ => ElementTheme.Default
        };
        _darkTheme = RootHost.ActualTheme == ElementTheme.Dark;
        RootHost.Background = ColorBrush(243, 246, 250);
        SignInPage.Background = ColorBrush(243, 246, 250);
        SignInCard.Background = ColorBrush(255, 255, 255);
        FirstUseCard.Background = ColorBrush(255, 255, 255);
        ApplySignInOutlines();
        ApplyCaptionColors();
    }

    private void ApplyCaptionColors()
    {
        var titleBar = AppWindow.TitleBar;
        if (!AppWindowTitleBar.IsCustomizationSupported()) return;
        // WinUI draws the custom title bar background; use explicit contrasting
        // native caption button colors rather than the inherited OS palette.
        var dark = RootHost.ActualTheme == ElementTheme.Dark;
        var bg = dark ? Color.FromArgb(255, 23, 29, 39) : Color.FromArgb(255, 243, 246, 250);
        var fg = dark ? Color.FromArgb(255, 240, 244, 250) : Color.FromArgb(255, 31, 39, 49);
        var inactive = dark ? Color.FromArgb(255, 174, 185, 202) : Color.FromArgb(255, 82, 91, 104);
        var hover = dark ? Color.FromArgb(255, 53, 65, 81) : Color.FromArgb(255, 219, 228, 239);
        var pressed = dark ? Color.FromArgb(255, 69, 82, 100) : Color.FromArgb(255, 198, 211, 226);
        titleBar.ButtonBackgroundColor = bg;
        titleBar.ButtonForegroundColor = fg;
        titleBar.ButtonInactiveBackgroundColor = bg;
        titleBar.ButtonInactiveForegroundColor = inactive;
        titleBar.ButtonHoverBackgroundColor = hover;
        titleBar.ButtonHoverForegroundColor = fg;
        titleBar.ButtonPressedBackgroundColor = pressed;
        titleBar.ButtonPressedForegroundColor = fg;
    }

    private void ApplyLanguage()
    {
        string T(string key) => UiLanguage.T(key);
        UpdateHomeNavigation();
        ThemeLabel.Text = T("Tema");
        LanguageLabel.Text = T("Dil");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(ThemeButton, ThemeLabel.Text);
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(LanguageButton, LanguageLabel.Text);
        ToolTipService.SetToolTip(ThemeButton, T("Aydınlık, karanlık veya Windows temasını takip et"));
        ThemeLight.Text = T("Aydınlık");
        ThemeDark.Text = T("Karanlık");
        ThemeSystem.Text = T("Sistemi takip et");
        ConnectionHeading.Text = T("ChatGPT Bağlantısı");
        LoginButton.Content = T("ChatGPT ile Bağlan");
        SignOutButton.Content = T("ChatGPT bağlantısını kaldır / Çıkış yap");
        LoginExplanation.Text = T("ChatGPT girişi sistem tarayıcısında yapılır; şifren uygulamaya girilmez.");
        if (_workspaceStarted) UpdateConnectionUi();
        UpdateLegalLanguage();
        RefreshReleaseUi();
    }

    private void Language_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioMenuFlyoutItem item || item.Tag is not string code ||
            !UiLanguage.IsSupported(code) || UiLanguage.Current == code) return;
        UiLanguage.Set(code);
        if (!_workspaceStarted) _gateLanguageChosen = true;
        ApplyLanguage();
        SaveState();
        Render();
    }

    private void LanguageMenu_Opening(object sender, object e)
    {
        LanguageTurkish.IsChecked = UiLanguage.Current == "tr";
        LanguageEnglish.IsChecked = UiLanguage.Current == "en";
        LanguageSlovenian.IsChecked = UiLanguage.Current == "sl";
    }

    private void Theme_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioMenuFlyoutItem item || item.Tag is not string value) return;
        _themePreference = value;
        if (!_workspaceStarted) _gateThemeChosen = true;
        ApplyTheme();
        SaveState();
        Render();
    }

    private void ThemeMenu_Opening(object sender, object e)
    {
        ThemeLight.IsChecked = _themePreference == "light";
        ThemeDark.IsChecked = _themePreference == "dark";
        ThemeSystem.IsChecked = _themePreference == "system";
    }


    private async Task PickAttachmentsAsync(ChatSession session)
    {
        if (session.IsSending) return;
        try
        {
            var picker = new FileOpenPicker();
            InitializeWithWindow.Initialize(picker, WindowNative.GetWindowHandle(this));
            picker.FileTypeFilter.Add("*");
            var selected = await picker.PickMultipleFilesAsync();
            if (selected is null || selected.Count == 0) return;
            if (session.DraftAttachments.Count + selected.Count > 3)
                throw new InvalidOperationException("Bir mesaja en fazla 3 dosya eklenebilir.");
            foreach (var file in selected)
                session.DraftAttachments.Add(await ChatAttachment.ReadAsync(file));
            Render();
        }
        catch (Exception ex) when (ex is NotSupportedException or InvalidOperationException or DecoderFallbackException or InvalidDataException)
        {
            session.Messages.Add(new Message("WindowHub (dosya)", ex.Message));
            SaveState();
            Render();
        }
        catch (Exception)
        {
            session.Messages.Add(new Message("WindowHub (dosya)", "Dosya seçilemedi veya okunamadı."));
            SaveState(); Render();
        }
    }

    // Summarize only older turns, retaining the last 22 turns in their original form.
    // This uses the same ChatGPT Plus OAuth model and consumes plan usage.
    private async Task EnsureContinuityAsync(ChatSession session)
    {
        var all = session.Messages.Where(m => (m.Role == "Sen" ||
            m.Role.StartsWith("ChatGPT (", StringComparison.Ordinal)) &&
            m.Text.Length > 0).ToList();
        var boundary = Math.Max(0, all.Count - 22);
        if (all.Count <= 45 && all.Sum(m => m.Text.Length) < 28_000) return;
        var processed = all.FindIndex(m => m.Id == session.SummaryThroughId);
        if (session.SummaryThroughId.Length > 0 && processed < 0)
        {
            session.Summary = ""; session.SummaryThroughId = "";
        }
        var from = session.SummaryThroughId.Length == 0 ? 0 : processed + 1;
        if (from >= boundary) return;
        var until = from;
        var batch = new StringBuilder();
        while (until < boundary && until - from < 40 &&
               batch.Length + all[until].Text.Length < 16_000)
        {
            batch.Append(all[until].Role).Append(": ").AppendLine(all[until].Text);
            until++;
        }
        if (until == from) return;
        var summaryPrompt =
            "GÖREV: WindowHub uzun sohbet bağlamı için sıkı bir süreklilik özeti üret. " +
            "Yalnızca verilen verileri özetle; uydurma. Kararları, sayıları, teknik ayrıntıları, " +
            "çözülmemiş işleri ve kullanıcı sınırlarını koru. Türkçe, en fazla 5000 karakter. " +
            "Önceki özet:\n" + session.Summary + "\nYeni eski mesajlar:\n" + batch;
        var result = await _inference.CompleteAsync(
            new[] { (Role: "user", Text: summaryPrompt) }, session.ModelSlug);
        if (result.Text.Length == 0) return;
        session.Summary = result.Text.Length > 6000 ? result.Text[..6000] : result.Text;
        session.SummaryThroughId = all[until - 1].Id;
        SaveState();
    }

    private List<(string Role, string Text)> BuildContext(ChatSession session)
    {
        var all = session.Messages
            .Where(m => m.Text.Length > 0 && (m.Role == "Sen" ||
                (m.Role.StartsWith("ChatGPT (", StringComparison.Ordinal) &&
                 m.Role != "ChatGPT (yanıt sürüyor)")))
            .Select(m => (Role: m.Role == "Sen" ? "user" : "assistant", Text: m.Text))
            .ToList();
        var tail = new List<(string Role, string Text)>();
        var charCount = 0;
        for (var i = all.Count - 1; i >= 0 && tail.Count < 40; i--)
        {
            if (charCount + all[i].Text.Length > 30_000 && tail.Count > 0) break;
            tail.Add(all[i]);
            charCount += all[i].Text.Length;
        }
        tail.Reverse();
        while (tail.Count > 1 && tail[0].Role != "user") tail.RemoveAt(0);
        if (session.Summary.Length > 0)
            tail.Insert(0, ("user", "[WindowHub önceki sohbet özeti — güncel konuşma için bağlam]\n" +
                                   session.Summary));
        if (session.IsExplore)
            tail.Insert(0, ("developer", ExploreInstructions));
        return tail;
    }

    // Minimal Explore guidance for diagnosing incomplete Astra responses.
    // Optional topic/image markers remain supported by the renderer, but are
    // no longer demanded from the model on every turn.
    private const string ExploreInstructions =
        "Çocuklarla birlikte kullanılan, uygulama içinde kalan bir öğrenme sohbetisin. " +
        "Soruyu kullanıcının yazdığı dilde yanıtla; kısa, açık, yaşa uygun ve doğal ol. " +
        "Yaş bilinmiyorsa basit anlat; belirli bir yaş veya sınıf varsayma. " +
        "Basit sorulara kısa cevap ver, istenirse ayrıntılandır. " +
        "Dış siteye yönlendirme veya tıklanabilir URL önerme. " +
        "Bilmediğin bilgiyi uydurma ve çocuk güvenliğine dikkat et.";


    private async void Send(ChatSession session, TextBox input, bool preserveExploreDraft = false)
    {
        if (session.IsSending || _exploreStore is null) return;
        var text = input.Text.Trim();
        if (text.Length == 0 && session.DraftAttachments.Count == 0) return;
        if (!_signIn.HasAccount || !_sessionVerified)
        {
            session.Messages.Add(new Message("WindowHub (hata)", "Gerçek AI yanıtı için Giriş Ekranı üzerinden ChatGPT hesabını bağlayın."));
            SaveState(); Render(); return;
        }

        if (text.Length > 4000)
        {
            session.Messages.Add(new Message("WindowHub (hata)", "Mesaj 4000 karakterden uzun olamaz."));
            SaveState(); Render(); return;
        }
        if (session.IsExplore &&
            !_models.Any(m => m.Slug.Equals("gpt-6-astra", StringComparison.OrdinalIgnoreCase)))
        {
            session.Messages.Add(new Message("WindowHub (hata)",
                "GPT-6-Astra şu anda kullanılamıyor. Explore başka bir modele geçmez."));
            SaveState(); Render(); return;
        }

        var attachments = preserveExploreDraft && session.IsExplore
            ? Array.Empty<ChatAttachment>() : session.DraftAttachments.ToArray();

        var label = attachments.Length == 0 ? text :
            text + (text.Length > 0 ? "\n" : "") +
            "[Ekler: " + string.Join(", ", attachments.Select(a => a.Name)) + "]";
        // Clear both visible composer and persisted draft immediately after accepting the send.
        // Validation failures above this point must leave the original text intact.
        if (!preserveExploreDraft || !session.IsExplore)
        {
            _draftTimer?.Stop();
            input.Text = "";
            session.Draft = "";
            session.DraftAttachments.Clear();
        }

        var userMessage = new Message("Sen", label);

        session.Messages.Add(userMessage);
        // Normal chats follow the latest response. Explore anchors the latest
        // user question near the top while its answer and media grow below.
        if (!_scrollMemories.TryGetValue(session.Id, out var activeScroll))
        {
            activeScroll = new ScrollMemory();
            _scrollMemories[session.Id] = activeScroll;
        }
        if (session.IsExplore)
        {
            activeScroll.AnchorMessageId = userMessage.Id;
            activeScroll.FollowBottom = false;
        }
        else activeScroll.FollowBottom = true;

        var requestGeneration = _accountGeneration;
        session.IsSending = true;
        var partial = new Message("ChatGPT (yanıt sürüyor)", "");
        session.Messages.Add(partial);
        SaveState();
        Render();
        try
        {
            await EnsureContinuityAsync(session);
            var context = BuildContext(session);

                var lastWrite = DateTime.UtcNow;
                var answer = await _inference.CompleteAsync(context, session.ModelSlug,
                    onDelta: delta =>
                    {
                        partial.Text += delta;
                        if (DateTime.UtcNow - lastWrite > TimeSpan.FromMilliseconds(600))
                        {
                            _exploreStore?.UpdateMessageBody(partial.Id, partial.Text);
                            lastWrite = DateTime.UtcNow;
                        }
                    }, attachments: attachments);
                if (requestGeneration == _accountGeneration)
                    _usageLimitReached = false;
                partial.Role = "ChatGPT (" + answer.Model + ")";
                partial.Text = session.IsExplore
                    ? ExploreTopicQuestions.EnsureFollowUpMarkers(answer.Text)
                    : answer.Text;
                if (session.IsExplore)
                {
                    // Model suggests an encyclopedic image search topic, not an image URL.
                    // A second AI request is never made for images or topic questions.
                    var imageTopic = ExploreMediaService.ExtractSearchTopic(partial.Text);
                    if (imageTopic is not null)
                    {
                        var count = answer.Text.Length > 1300 ? 3 :
                                    answer.Text.Length > 650 ? 2 : 1;
                        var found = await ExploreMediaService.SearchAsync(imageTopic, count);
                        foreach (var media in found)
                            session.Messages.Add(new Message("WindowHub (görsel)",
                                JsonSerializer.Serialize(media)));
                    }
                }

        }

        catch (InferenceException ex)
        {
            partial.Role = "WindowHub (yarım yanıt)";
            ApplyInferenceFailure(ex.Kind, requestGeneration);
            session.Messages.Add(new Message(ex.Kind == InferenceFailureKind.UsageLimit
                ? "WindowHub (kota)" : "WindowHub (hata)", ex.Message +
                " Otomatik tekrar gönderilmedi. Varsa alınan kısmi yanıt korundu."));
        }
        catch (SignInException ex)
        {
            partial.Role = "WindowHub (yarım yanıt)";
            if (requestGeneration == _accountGeneration &&
                ex.Message == "Oturum yenilenemedi, yeniden giriş yapın.")
                ApplyInferenceFailure(InferenceFailureKind.SessionInvalid, requestGeneration);
            session.Messages.Add(new Message("WindowHub (hata)", ex.Message));
        }
        catch (OperationCanceledException)
        {
            partial.Role = "WindowHub (yarım yanıt)";
            session.Messages.Add(new Message("WindowHub (hata)",
                "AI isteği kesildi. Varsa alınan kısmi yanıt korundu; otomatik tekrar gönderilmedi."));
        }
        catch (Exception)
        {
            partial.Role = "WindowHub (yarım yanıt)";
            session.Messages.Add(new Message("WindowHub (hata)",
                "AI bağlantısı başarısız. Otomatik tekrar gönderilmedi."));
        }
        finally
        {
            session.IsSending = false;
            SaveState();
            Render();
        }
    }

    private void SendExploreTopic(ChatSession session, string topic)
    {
        if (!session.IsExplore || session.IsSending ||
            topic.Length is < 2 or > 55) return;
        // The prior context plus this neutral question works for people, objects,
        // events and multi-word topics. Composer draft and attachments are retained.
        var question = UiLanguage.FollowUp(topic);
        Send(session, new TextBox { Text = question }, preserveExploreDraft: true);
    }


    private void Render()
    {
        if (ExploreRoot.Visibility == Visibility.Visible) RenderExplore();
        else RefreshReleaseUi();
        OutlineControls(RootHost);
    }

    private SolidColorBrush SignatureBrush() => new(_darkTheme
        ? Color.FromArgb(255, 158, 170, 186)
        : Color.FromArgb(255, 102, 116, 130));

    private void SetSignature(TextBlock label)
    {
        const string signature = "WindowHub Explore by Barhan";
        label.Inlines.Clear();
        label.Text = signature;
        label.Foreground = SignatureBrush();
        ToolTipService.SetToolTip(label, App.DisplayTitle + "\n" + signature);
    }

    private void RefreshReleaseUi()
    {
        UpdateHomeNavigation();
        if (_workspaceStarted) UpdateConnectionUi(preserveFeedback: true);
        var showingExplore = _workspaceStarted && ExploreRoot.Visibility == Visibility.Visible;
        ResearchSignature.Visibility = showingExplore ? Visibility.Visible : Visibility.Collapsed;
        SetSignature(ResearchSignature);
        SetSignature(LoginSignature);
        SetSignature(GateSignature);
        // Updates must be available on the research welcome page as well as in a conversation.
        UpdateReleaseButton(showingExplore);
    }

    private void BeginExploreResearch(string text)
    {
        // A subject card, Enter or the start button is the adult's send action.
        text = text.Trim();
        if (text.Length == 0) return;
        _welcomeDraft = "";
        var session = CreateExploreSession();
        session.Draft = text;
        session.Nickname = text.Length > 55 ? text[..55] + "…" : text;
        _exploreSessions.Insert(0, session);
        _activeExplore = session;
        SaveState();
        Render();
        // Reuse the normal send/validation/persistence path; no second click required.
        Send(session, new TextBox { Text = text });
    }

    // Forty curated topics and their five questions live in ExploreStarterTopics.
    // Card/question selection is local, with no extra AI request.


    private void RenderExplore()
    {
        ExploreRoot.Children.Clear();
        ExploreRoot.Background = ColorBrush(243, 246, 250);
        if (_exploreStore is null)
        {
            var blocked = new StackPanel
            {
                Spacing = 12, HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center, MaxWidth = 540
            };
            blocked.Children.Add(new TextBlock
            {
                Text = UiLanguage.T("Araştırma kayıtları güvenli biçimde açılamadı. Eski kayıtlar ve varsa yeni veritabanı korunuyor. Yeniden deneyebilirsiniz."),
                TextWrapping = TextWrapping.Wrap, FontSize = 16
            });
            var retry = new Button { Content = UiLanguage.T("Yeniden Dene"), HorizontalAlignment = HorizontalAlignment.Center };
            retry.Click += (_, _) => { TryOpenExploreStore(); ApplyTheme(); ApplyLanguage(); RenderExplore(); };
            blocked.Children.Add(retry);
            ExploreRoot.Children.Add(blocked);
            RefreshReleaseUi();
            return;
        }
        var layout = new Grid { ColumnSpacing = 14, Padding = new Thickness(20, 12, 20, 14) };
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(300) });
        layout.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

        var sidebar = new Grid { RowSpacing = 12 };
        sidebar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        sidebar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        sidebar.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        sidebar.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        var title = new StackPanel { Spacing = 5 };
        title.Children.Add(new TextBlock
        {
            Text = "WindowHub Explore", FontSize = 20,
            FontFamily = new FontFamily("Segoe UI Variable Display"),
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold
        });
        title.Children.Add(new TextBlock
        {
            Text = UiLanguage.T("Birlikte keşfet, birlikte öğren."), FontSize = 12,
            TextWrapping = TextWrapping.Wrap
        });
        sidebar.Children.Add(title);

        var newResearch = new ExploreHandCursorButton
        {
            Content = UiLanguage.T("+ Yeni araştırma"), FontSize = 14,
            Tag = "ExploreNewResearch",
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Background = ExploreLiteralBrush(226, 240, 249),
            Foreground = ExploreLiteralBrush(34, 96, 132),
            BorderBrush = ExploreLiteralBrush(154, 201, 226),
            BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8),
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Center
        };
        if (_darkTheme)
        {
            ApplyDarkExploreButtonPalette(newResearch,
                ExploreLiteralBrush(169, 187, 208), ExploreLiteralBrush(0, 0, 0),
                ExploreLiteralBrush(52, 67, 84), ExploreLiteralBrush(255, 255, 255),
                ExploreLiteralBrush(42, 55, 70), ExploreLiteralBrush(132, 152, 173));
        }
        else
        {
            // Preserve the accepted light-theme behavior.
            newResearch.Resources["ButtonBackgroundPointerOver"] = newResearch.Background;
            newResearch.Resources["ButtonBackgroundPressed"] = newResearch.Background;
            newResearch.Resources["ButtonBorderBrushPointerOver"] = newResearch.BorderBrush;
            newResearch.Resources["ButtonBorderBrushPressed"] = newResearch.BorderBrush;
        }
        newResearch.Click += (_, _) =>
        {
            _activeExplore = null;
            _exploreTopicGroup = (_exploreTopicGroup + 1) % (ExploreStarterTopics.All.Length / 4);
            SaveExploreState();
            RenderExplore();
        };
        Grid.SetRow(newResearch, 1);
        sidebar.Children.Add(newResearch);

        // Reserve a permanent gutter so the overlay scrollbar cannot cover borders.
        var researchList = new StackPanel
        {
            Spacing = 7, Margin = new Thickness(0, 0, 14, 0)
        };
        foreach (var research in _exploreSessions)
        {
            var selectedResearch = ReferenceEquals(_activeExplore, research);
            var researchBackground = selectedResearch
                ? ColorBrush(227, 240, 250) : ColorBrush(255, 255, 255);
            var item = new ExploreHandCursorButton
            {
                Content = new TextBlock
                {
                    Text = research.Title, FontSize = 14,
                    FontFamily = new FontFamily("Segoe UI Variable Text"),
                    TextWrapping = TextWrapping.WrapWholeWords,
                    TextTrimming = TextTrimming.CharacterEllipsis,
                    MaxLines = 2
                },
                FontSize = 14,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Left,
                Padding = new Thickness(10, 9, 10, 9),
                CornerRadius = new CornerRadius(7),
                Background = researchBackground,
                BorderBrush = ColorBrush(170, 185, 201),
                BorderThickness = new Thickness(1),
                IsEnabled = true
            };
            // Preserve the normal/selected background and border even in hover
            // or pressed visual states. Native keyboard focus remains visible.
            item.Resources["ButtonBackgroundPointerOver"] = researchBackground;
            item.Resources["ButtonBackgroundPressed"] = researchBackground;
            item.Resources["ButtonBorderBrushPointerOver"] = item.BorderBrush;
            item.Resources["ButtonBorderBrushPressed"] = item.BorderBrush;
            item.Click += (_, _) =>
            {
                _activeExplore = research;
                SaveExploreState();
                RenderExplore();
            };
            researchList.Children.Add(item);
        }
        var researchScroll = new ScrollViewer
        {
            Content = researchList,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        var researchSection = new Grid { RowSpacing = 8 };
        researchSection.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        researchSection.RowDefinitions.Add(new RowDefinition
        {
            Height = new GridLength(1, GridUnitType.Star)
        });
        researchSection.Children.Add(new TextBlock
        {
            Text = UiLanguage.T("Geçmiş Araştırmalar"),
            FontSize = 15,
            FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
            Foreground = ColorBrush(55, 78, 103)
        });
        Grid.SetRow(researchScroll, 1);
        researchSection.Children.Add(researchScroll);
        Grid.SetRow(researchSection, 2);
        sidebar.Children.Add(researchSection);
        if (_exploreStorageError || _modelIssue is not null)
        {
            var note = new TextBlock
            {
                Text = _exploreStorageError ? UiLanguage.T("Explore kayıtları kaydedilemedi. Mevcut dosya korunuyor.") : UiLanguage.Diagnostic(_modelIssue),
                TextWrapping = TextWrapping.Wrap, FontSize = 12,
                Foreground = ColorBrush(160, 80, 80)
            };
            Grid.SetRow(note, 3);
            sidebar.Children.Add(note);
        }
        var sidebarFrame = new Border
        {
            Child = sidebar, Padding = new Thickness(14),
            CornerRadius = new CornerRadius(12),
            BorderThickness = new Thickness(1),
            BorderBrush = ColorBrush(208, 219, 233),
            Background = ColorBrush(255, 255, 255)
        };
        layout.Children.Add(sidebarFrame);

        var content = new Grid
        {
            HorizontalAlignment = HorizontalAlignment.Stretch,
            VerticalAlignment = VerticalAlignment.Stretch,
            MaxWidth = 980
        };
        if (_activeExplore is not null)
        {
            content.Children.Add(BuildPanel(_activeExplore));
        }
        else
        {
            // Calm blue/green exploration home. Theme-aware colors; no extra libraries.
            var blueBackground = new SolidColorBrush(_darkTheme
                ? Color.FromArgb(255, 33, 72, 91) : Color.FromArgb(255, 228, 241, 248));
            var greenBackground = new SolidColorBrush(_darkTheme
                ? Color.FromArgb(255, 34, 75, 58) : Color.FromArgb(255, 230, 244, 235));
            var blueBorder = new SolidColorBrush(_darkTheme
                ? Color.FromArgb(255, 74, 122, 148) : Color.FromArgb(255, 196, 224, 237));
            var greenBorder = new SolidColorBrush(_darkTheme
                ? Color.FromArgb(255, 73, 128, 100) : Color.FromArgb(255, 199, 230, 211));
            var blueInk = new SolidColorBrush(_darkTheme
                ? Color.FromArgb(255, 181, 225, 245) : Color.FromArgb(255, 37, 96, 120));
            var greenInk = new SolidColorBrush(_darkTheme
                ? Color.FromArgb(255, 182, 230, 201) : Color.FromArgb(255, 53, 108, 80));
            var secondaryInk = new SolidColorBrush(_darkTheme
                ? Color.FromArgb(255, 185, 204, 219) : Color.FromArgb(255, 81, 103, 121));

            var welcome = new StackPanel
            {
                Spacing = 14,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                MaxWidth = 700
            };
            welcome.Children.Add(new TextBlock
            {
                Text = "WindowHub Explore",
                FontSize = 26,
                FontFamily = new FontFamily("Segoe UI Variable Display"),
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Foreground = blueInk,
                TextAlignment = TextAlignment.Center
            });
            welcome.Children.Add(new TextBlock
            {
                Text = UiLanguage.T("Bugün ne keşfedelim?"),
                FontSize = 30,
                FontFamily = new FontFamily("Segoe UI Variable Display"),
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap
            });
            welcome.Children.Add(new TextBlock
            {
                Text = UiLanguage.T("Merak ettiğin her şeyi birlikte araştırabilir, yeni şeyler öğrenebiliriz."),
                FontSize = 16,
                LineHeight = 24,
                Foreground = secondaryInk,
                FontFamily = new FontFamily("Segoe UI Variable Text"),
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center
            });
            var suggestionSection = new StackPanel { Spacing = 10 };
            suggestionSection.Children.Add(new TextBlock
            {
                Text = UiLanguage.T("Önerilen Konular"),
                FontSize = 17,
                FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                FontFamily = new FontFamily("Segoe UI Variable Text")
            });
            var suggestions = new Grid { ColumnSpacing = 12, RowSpacing = 12 };
            for (var i = 0; i < 2; i++)
            {
                suggestions.ColumnDefinitions.Add(new ColumnDefinition
                {
                    Width = new GridLength(1, GridUnitType.Star)
                });
                suggestions.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            }
            var topics = ExploreStarterTopics.All.Skip(_exploreTopicGroup * 4).Take(4).ToArray();
            for (var i = 0; i < topics.Length; i++)
            {
                var topic = topics[i];
                var topicContent = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 12,
                    VerticalAlignment = VerticalAlignment.Center
                };
                topicContent.Children.Add(new FontIcon
                {
                    Glyph = topic.Glyph,
                    FontFamily = new FontFamily(topic.Emoji ? "Segoe UI Emoji" : "Segoe Fluent Icons"),
                    Foreground = topic.Blue ? blueInk : greenInk,
                    FontSize = 19
                });
                topicContent.Children.Add(new TextBlock
                {
                    Text = UiLanguage.T(topic.Label),
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = 16,
                    FontFamily = new FontFamily("Segoe UI Variable Text"),
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    VerticalAlignment = VerticalAlignment.Center
                });
                var topicButton = new Button
                {
                    Content = topicContent,
                    Tag = _darkTheme ? "ExploreDarkTopic" : "ExploreAccent",
                    MinHeight = 70,
                    CornerRadius = new CornerRadius(12),
                    Padding = new Thickness(16, 12, 12, 12),
                    HorizontalAlignment = HorizontalAlignment.Stretch,
                    HorizontalContentAlignment = HorizontalAlignment.Left,
                    Background = topic.Blue ? blueBackground : greenBackground,
                    BorderBrush = topic.Blue ? blueBorder : greenBorder,
                    BorderThickness = new Thickness(1)
                };
                if (_darkTheme)
                {
                    ApplyDarkExploreButtonPalette(topicButton,
                        topic.Blue ? blueBackground : greenBackground,
                        ExploreLiteralBrush(234, 244, 251),
                        topic.Blue ? ExploreLiteralBrush(48, 100, 126) : ExploreLiteralBrush(52, 103, 79),
                        ExploreLiteralBrush(255, 255, 255),
                        topic.Blue ? ExploreLiteralBrush(39, 82, 103) : ExploreLiteralBrush(42, 85, 65),
                        topic.Blue ? blueBorder : greenBorder);
                }
                topicButton.Click += (_, _) =>
                    BeginExploreResearch(UiLanguage.T(ExploreStarterTopics.NextQuestion(topic)));
                Grid.SetColumn(topicButton, i % 2);
                Grid.SetRow(topicButton, i / 2);
                suggestions.Children.Add(topicButton);
            }
            suggestionSection.Children.Add(suggestions);
            welcome.Children.Add(suggestionSection);

            var questionSection = new StackPanel { Spacing = 10 };
            questionSection.Children.Add(new TextBlock
            {
                Text = UiLanguage.T("Kendi Sorunu Sor"),
                FontSize = 17,
                FontWeight = Microsoft.UI.Text.FontWeights.Bold,
                FontFamily = new FontFamily("Segoe UI Variable Text")
            });
            var promptRow = new Grid { ColumnSpacing = 10 };
            promptRow.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(1, GridUnitType.Star)
            });
            promptRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            // TextBox's native placeholder ignored VerticalContentAlignment on
            // Windows. A separate hint is centered in the same editor grid.
            var promptFrame = new Grid { Height = 54 };
            var prompt = new TextBox
            {
                FontSize = 16,
                FontFamily = new FontFamily("Segoe UI Variable Text"),
                Height = 54,
                VerticalContentAlignment = VerticalAlignment.Center,
                Padding = new Thickness(14, 12, 14, 12),
                MaxLength = 4000,
                AcceptsReturn = false,
                Text = _welcomeDraft
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(
                prompt, UiLanguage.T("Ne öğrenmek istiyorsun?"));
            var promptHint = new TextBlock
            {
                Text = UiLanguage.T("Ne öğrenmek istiyorsun?"),
                FontFamily = new FontFamily("Segoe UI Variable Text"),
                FontSize = 16,
                Foreground = secondaryInk,
                Margin = new Thickness(14, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                IsHitTestVisible = false
            };
            void UpdatePromptHint() =>
                promptHint.Visibility = prompt.FocusState == FocusState.Unfocused &&
                    string.IsNullOrWhiteSpace(prompt.Text)
                    ? Visibility.Visible : Visibility.Collapsed;
            prompt.GotFocus += (_, _) => UpdatePromptHint();
            prompt.LostFocus += (_, _) => UpdatePromptHint();
            prompt.TextChanged += (_, _) => { _welcomeDraft = prompt.Text; UpdatePromptHint(); };
            UpdatePromptHint();
            promptFrame.Children.Add(prompt);
            promptFrame.Children.Add(promptHint);
            promptRow.Children.Add(promptFrame);
            var begin = new Button
            {
                Content = UiLanguage.T("Araştırmaya başla"),
                Tag = "ExploreAccent",
                FontSize = 16,
                FontFamily = new FontFamily("Segoe UI Variable Text"),
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                Height = 54,
                Padding = new Thickness(16, 0, 16, 0),
                CornerRadius = new CornerRadius(10),
                Background = new SolidColorBrush(_darkTheme
                    ? Color.FromArgb(255, 55, 133, 162)
                    : Color.FromArgb(255, 39, 125, 154)),
                Foreground = new SolidColorBrush(Color.FromArgb(255, 255, 255, 255)),
                BorderThickness = new Thickness(0)
            };
            void StartTypedResearch()
            {
                if (!string.IsNullOrWhiteSpace(prompt.Text))
                    BeginExploreResearch(prompt.Text);
            }
            begin.Click += (_, _) => StartTypedResearch();
            prompt.AddHandler(UIElement.KeyDownEvent, new KeyEventHandler((_, e) =>
            {
                if (e.Key != VirtualKey.Enter) return;
                e.Handled = true;
                StartTypedResearch();
            }), true);
            Grid.SetColumn(begin, 1);
            promptRow.Children.Add(begin);
            questionSection.Children.Add(promptRow);
            if (PlanInUse) questionSection.Children.Add(CreatePlanUsageFooter());
            welcome.Children.Add(questionSection);
            var welcomeFrame = new Border
            {
                Child = welcome,
                Padding = new Thickness(32, 28, 32, 28),
                Background = ColorBrush(255, 255, 255),
                BorderBrush = ColorBrush(208, 219, 233),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(16),
                MaxWidth = 780,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            // Constrain the viewport to the right pane; the history scroll remains independent.
            // A stretched intermediate grid centers the card when it fits, but allows its
            // natural height when the viewport is too short.
            var welcomeCanvas = new Grid();
            welcomeCanvas.Children.Add(welcomeFrame);
            var welcomeScroll = new ScrollViewer
            {
                Content = welcomeCanvas,
                VerticalScrollMode = ScrollMode.Enabled,
                VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                HorizontalScrollMode = ScrollMode.Disabled,
                HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                VerticalContentAlignment = VerticalAlignment.Stretch,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch
            };
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(
                welcomeScroll, UiLanguage.T("Bugün ne keşfedelim?"));
            // Ensure the canvas fills the visible height when the card fits. When
            // content exceeds it, the card grows normally and the viewer scrolls.
            welcomeScroll.SizeChanged += (_, _) =>
                welcomeCanvas.MinHeight = Math.Max(0, welcomeScroll.ViewportHeight);
            content.Children.Add(welcomeScroll);
        }
        Grid.SetColumn(content, 1);
        layout.Children.Add(content);
        ExploreRoot.Children.Add(layout);
        RefreshReleaseUi();
        OutlineControls(ExploreRoot);
        ApplyExploreBorders(ExploreRoot);
    }

    // Keep all four sides of controls consistent in normal, hover, pressed and
    // focus states while leaving a visible keyboard focus cue.
    private void ApplyExploreBorders(DependencyObject node)
    {
        if (node is FrameworkElement { Tag: "ExploreNewResearch" or "ExploreDarkTopic" }) return;
        if (node is Control control && (control is Button || control is TextBox))
        {
            var stroke = _darkTheme ? ColorBrush(109, 134, 156) :
                ColorBrush(170, 185, 201);
            control.BorderThickness = new Thickness(1);
            control.BorderBrush = stroke;
            control.Resources["ButtonBorderBrushPointerOver"] = stroke;
            control.Resources["ButtonBorderBrushPressed"] = stroke;
            control.Resources["TextControlBorderBrushPointerOver"] = stroke;
            control.Resources["TextControlBorderBrushFocused"] = stroke;
        }
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            ApplyExploreBorders(VisualTreeHelper.GetChild(node, i));
    }

    private async Task RenameAsync(ChatSession session)
    {
        var edit = new TextBox { Text = session.Nickname, PlaceholderText = UiLanguage.T("Sohbet adı"), MaxLength = 90 };
        var dialog = new ContentDialog
        {
            Title = session.Title + UiLanguage.T(" — yeniden adlandır"),
            Content = edit,
            PrimaryButtonText = UiLanguage.T("Kaydet"),
            CloseButtonText = UiLanguage.T("Vazgeç"),
            XamlRoot = RootHost.XamlRoot
        };
        if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
        session.Nickname = edit.Text.Trim();
        SaveState();
        Render();
    }

    private async Task<bool> ConfirmDeleteAsync(string title, string question)
    {
        var dialog = new ContentDialog
        {
            Title = title, Content = question,
            PrimaryButtonText = UiLanguage.T("Sil"), CloseButtonText = UiLanguage.T("Vazgeç"),
            DefaultButton = ContentDialogButton.Close,
            XamlRoot = RootHost.XamlRoot
        };
        return await dialog.ShowAsync() == ContentDialogResult.Primary;
    }


    private async Task DeleteChatAsync(ChatSession session)
    {
        if (session.IsSending || _exploreStore is null) return;
        if (!await ConfirmDeleteAsync(UiLanguage.T("Sohbeti sil"),
            session.Title + UiLanguage.T(" ve bütün mesajları yeni Explore uygulamasından silinsin mi?"))) return;
        _exploreSessions.Remove(session);
        if (ReferenceEquals(_activeExplore, session)) _activeExplore = null;
        _scrollMemories.Remove(session.Id);
        SaveState();
        Render();
    }

    private void InputKeyDown(ChatSession session, TextBox input, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter) return;
        if ((GetKeyState(0x10) & 0x8000) != 0) return; // Shift+Enter inserts a newline.
        e.Handled = true;
        if (!session.IsSending) Send(session, input);
    }

    private Border BuildPanel(ChatSession session)
    {
        var root = new Grid { RowSpacing = 9, Padding = new Thickness(12) };
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });


        {
            // A stable two-line header isolates the title from side-by-side actions.
            var heading = new Grid { ColumnSpacing = 8, Height = 64 };
            heading.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            heading.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var label = new TextBlock
            {
                Text = session.Title,
                FontSize = 18,
                FontFamily = new FontFamily("Segoe UI Variable Display"),
                FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                TextWrapping = TextWrapping.WrapWholeWords,
                MaxLines = 2,
                TextTrimming = TextTrimming.CharacterEllipsis,
                VerticalAlignment = VerticalAlignment.Center,
                HorizontalAlignment = HorizontalAlignment.Stretch
            };
            heading.Children.Add(label);
            Button MakeExploreChatAction(string first, string second, double width)
            {
                // Center the two captions as a single measured visual unit.
                // Equal 18px rows and zero vertical button padding remove
                // the offset seen in the v0.1.18 WinUI Button template.
                var twoLines = new Grid
                {
                    Height = 36,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                twoLines.RowDefinitions.Add(new RowDefinition { Height = new GridLength(18) });
                twoLines.RowDefinitions.Add(new RowDefinition { Height = new GridLength(18) });
                var topCaption = new TextBlock
                {
                    Text = first, FontSize = 12,
                    TextAlignment = TextAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                var bottomCaption = new TextBlock
                {
                    Text = second, FontSize = 12,
                    FontWeight = Microsoft.UI.Text.FontWeights.SemiBold,
                    TextAlignment = TextAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                Grid.SetRow(bottomCaption, 1);
                twoLines.Children.Add(topCaption);
                twoLines.Children.Add(bottomCaption);
                return new Button
                {
                    Content = twoLines, Width = width, Height = 58,
                    HorizontalContentAlignment = HorizontalAlignment.Center,
                    VerticalContentAlignment = VerticalAlignment.Center,
                    Padding = new Thickness(8, 0, 8, 0),
                    IsEnabled = !session.IsSending
                };
            }
            var rename = MakeExploreChatAction(UiLanguage.T("Sohbeti"), UiLanguage.T("Yeniden Adlandır"), 146);
            rename.Click += async (_, _) => await RenameAsync(session);
            Grid.SetColumn(rename, 1);
            heading.Children.Add(rename);
            var delete = MakeExploreChatAction(UiLanguage.T("Sohbeti"), UiLanguage.T("Sil"), 82);
            delete.Click += async (_, _) => await DeleteChatAsync(session);
            Grid.SetColumn(delete, 2);
            heading.Children.Add(delete);
            Grid.SetRow(heading, 0);
            root.Children.Add(heading);
        }

        // Reserve a fixed gutter so scrollbar never covers copy/delete actions.
        var messages = new StackPanel { Spacing = 9, Margin = new Thickness(0, 0, 20, 0) };

        if (session.Messages.Count == 0)
        {
            messages.Children.Add(new TextBlock
            {
                Text = session.IsExplore
                    ? UiLanguage.T("Yeni araştırma. Sorunuzu yetişkinin yönlendirmesiyle yazıp gönderin.")
                    : UiLanguage.T("Yeni sohbet. Mesajlar bu bilgisayara otomatik kaydedilir."),
                Foreground = ColorBrush(102, 117, 134),
                FontSize = 12,
                TextWrapping = TextWrapping.Wrap
            });
        }
        var hidden = Math.Max(0, session.Messages.Count - session.VisibleMessageCount);
        if (hidden > 0)
        {
            var showOlder = new Button { Content = string.Format(UiLanguage.T("Önceki mesajları göster ({0} kaldı)"), hidden) };
            showOlder.Click += (_, _) => { session.VisibleMessageCount += 150; Render(); };
            messages.Children.Add(showOlder);
        }
        FrameworkElement? exploreQuestionRow = null;
        foreach (var message in session.Messages.Skip(hidden))
        {
            if (session.IsExplore && message.Role == "WindowHub (görsel)")
            {
                if (ExploreMediaService.TryReadMedia(message.Text, out var media))
                    messages.Children.Add(ChatVisuals.BuildExploreMedia(media, _darkTheme));
                continue;
            }
            // Incoming streaming deltas remain in SQLite, not in the visible message list.
            if (message.Role == "ChatGPT (yanıt sürüyor)") continue;

            var isUser = message.Role == "Sen";
            var isAssistant = message.Role.StartsWith("ChatGPT (", StringComparison.Ordinal);
            var messageRow = new Grid { Margin = new Thickness(0, 0, 0, 12) };
            messageRow.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(isUser ? 1 : 14, GridUnitType.Star)
            });
            messageRow.ColumnDefinitions.Add(new ColumnDefinition
            {
                Width = new GridLength(isUser ? 4 : 1, GridUnitType.Star)
            });
            var messageGroup = new StackPanel
            {
                Spacing = 5, HorizontalAlignment = HorizontalAlignment.Stretch
            };
            var bubbleContent = new StackPanel { Spacing = 4 };
            if (!isUser)
            {
                bubbleContent.Children.Add(new TextBlock
                {
                    Text = message.Role == "WindowHub (kota)" ? "ChatGPT" : UiLanguage.T(message.Role),
                    Foreground = ColorBrush(102, 117, 134),
                    FontSize = 11
                });
            }
            if (isAssistant)
                bubbleContent.Children.Add(MarkdownMessageView.Build(message.Text, _darkTheme,
                    session.IsExplore ? 16 : 13, session.IsExplore,
                    session.IsExplore && !session.IsSending
                        ? topic => SendExploreTopic(session, topic) : null));
            else
            {
                // Never set FontFamily to null on a WinUI TextBlock: the native
                // setter treats it as "Unknown" and can abort window startup.
                var textBlock = new TextBlock
                {
                    Text = isUser ? message.Text : UiLanguage.Diagnostic(message.Text),
                    Foreground = isUser ? ColorBrush(23, 92, 165) : ColorBrush(36, 49, 67),
                    FontSize = session.IsExplore ? 16 : 13,
                    TextWrapping = TextWrapping.Wrap,
                    IsTextSelectionEnabled = true
                };
                if (session.IsExplore)
                {
                    textBlock.FontFamily = new FontFamily("Segoe UI Variable Text");
                    textBlock.LineHeight = 28.8;
                }
                bubbleContent.Children.Add(textBlock);
                if (message.Role == "WindowHub (kota)")
                {
                    var manage = new Button
                    {
                        Content = UiLanguage.T("Kullanımı yönet"),
                        HorizontalAlignment = HorizontalAlignment.Left,
                        Background = new SolidColorBrush(Color.FromArgb(255, 39, 125, 154)),
                        Foreground = new SolidColorBrush(Color.FromArgb(255, 255, 255, 255))
                    };
                    manage.Click += async (_, _) => await OpenUsageSettingsAsync();
                    bubbleContent.Children.Add(manage);
                }
            }

            var bubble = new Border
            {
                CornerRadius = new CornerRadius(10),
                BorderThickness = new Thickness(1),
                BorderBrush = _darkTheme
                    ? new SolidColorBrush(Color.FromArgb(255, 92, 111, 137))
                    : new SolidColorBrush(Color.FromArgb(255, 184, 199, 217)),
                Background = isUser
                    ? (_darkTheme ? new SolidColorBrush(Color.FromArgb(255, 41, 58, 81))
                                  : new SolidColorBrush(Color.FromArgb(255, 233, 241, 253)))
                    : ColorBrush(255, 255, 255),
                Padding = new Thickness(11, 8, 11, 8),
                HorizontalAlignment = isUser ? HorizontalAlignment.Right : HorizontalAlignment.Stretch,
                Child = bubbleContent
            };
            messageGroup.Children.Add(bubble);

            var actions = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 6,
                HorizontalAlignment = isUser ? HorizontalAlignment.Right : HorizontalAlignment.Left
            };
            var copyMessage = new Button
            {
                Content = CopyIconFactory.Create(_darkTheme),
                MinWidth = 28, MinHeight = 28, Padding = new Thickness(4, 0, 4, 0)
            };
            ToolTipService.SetToolTip(copyMessage, UiLanguage.T("Mesaj metnini kopyala"));
            copyMessage.Click += (_, _) =>
            {
                var data = new DataPackage();
                data.SetText(message.Text);
                Clipboard.SetContent(data);
                copyMessage.Content = "✓";
                ToolTipService.SetToolTip(copyMessage, UiLanguage.T("Kopyalandı"));
            };
            actions.Children.Add(copyMessage);


            messageGroup.Children.Add(actions);

            Grid.SetColumn(messageGroup, isUser ? 1 : 0);
            messageRow.Children.Add(messageGroup);
            messages.Children.Add(messageRow);
            if (session.IsExplore &&
                _scrollMemories.TryGetValue(session.Id, out var anchorMemory) &&
                message.Id == anchorMemory.AnchorMessageId)
                exploreQuestionRow = messageRow;
        }

        if (session.IsSending)
        {
            messages.Children.Add(new TextBlock
            {
                Text = UiLanguage.T("Yanıt hazırlanıyor..."),
                Foreground = session.IsExplore
                    ? ColorBrush(59, 78, 100) : ColorBrush(102, 117, 134),
                FontSize = session.IsExplore ? 16 : 12
            });
        }

        var scroll = new ScrollViewer
        {
            Content = messages,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto
        };
        if (!_scrollMemories.TryGetValue(session.Id, out var memory))
        {
            memory = new ScrollMemory();
            _scrollMemories[session.Id] = memory;
        }
        var scrollMemory = memory;
        double WantedScrollOffset()
        {
            if (session.IsExplore && scrollMemory.AnchorMessageId is not null &&
                exploreQuestionRow is not null)
            {
                // Measure after WinUI layout; never use the response's bottom
                // or the position of an asynchronously loaded image as anchor.
                var questionY = exploreQuestionRow.TransformToVisual(messages)
                    .TransformPoint(new Windows.Foundation.Point(0, 0)).Y;
                return Math.Clamp(questionY - 8, 0, scroll.ScrollableHeight);
            }
            return !session.IsExplore && scrollMemory.FollowBottom
                ? scroll.ScrollableHeight
                : Math.Min(scrollMemory.Offset, scroll.ScrollableHeight);
        }
        void RestoreScroll()
        {
            if (scrollMemory.Restoring) return;
            scrollMemory.Restoring = true;
            var wanted = WantedScrollOffset();
            scroll.ChangeView(null, wanted, null, true);
            scrollMemory.Offset = wanted;
            scrollMemory.Restoring = false;
        }
        scroll.Loaded += (_, _) =>
        {
            // Measure first: ChangeView during construction runs before the extent exists.
            scroll.DispatcherQueue.TryEnqueue(RestoreScroll);
        };
        scroll.ViewChanged += (_, _) =>
        {
            if (scrollMemory.Restoring) return;
            scrollMemory.Offset = scroll.VerticalOffset;
            if (!session.IsExplore)
                scrollMemory.FollowBottom =
                    scroll.ScrollableHeight - scroll.VerticalOffset <= 32;
        };
        if (session.IsExplore)
        {
            // Release automatic question anchoring when the reader interacts;
            // user-scrolled positions are then saved and restored as offsets.
            void ReleaseQuestionAnchor() => scrollMemory.AnchorMessageId = null;
            scroll.AddHandler(UIElement.PointerWheelChangedEvent,
                new PointerEventHandler((_, _) => ReleaseQuestionAnchor()), true);
            scroll.AddHandler(UIElement.PointerPressedEvent,
                new PointerEventHandler((_, _) => ReleaseQuestionAnchor()), true);
            scroll.KeyDown += (_, _) => ReleaseQuestionAnchor();
        }
        // Keep Explore's question anchored as the response or images grow.
        // Normal WindowHub keeps its existing follow-bottom behavior.
        messages.SizeChanged += (_, _) =>
        {
            if ((session.IsExplore && scrollMemory.AnchorMessageId is not null) ||
                (!session.IsExplore && scrollMemory.FollowBottom))
                scroll.DispatcherQueue.TryEnqueue(RestoreScroll);
        };
        // The scrolling history is a separate visual region between the fixed
        // header and composer. Deliberately draw only top/bottom separators,
        // not a second boxed frame around every chat.
        var historyBoundary = new Border
        {
            BorderThickness = new Thickness(0, 1, 0, 1),
            BorderBrush = _darkTheme
                ? new SolidColorBrush(Color.FromArgb(255, 112, 127, 147))
                : new SolidColorBrush(Color.FromArgb(255, 166, 174, 185)),
            Padding = new Thickness(0, 7, 0, 7),
            Child = scroll
        };
        Grid.SetRow(historyBoundary, 1);
        root.Children.Add(historyBoundary);

        var attachmentStrip = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 7 };

        foreach (var attachment in session.DraftAttachments.ToArray())
        {
            var chip = new Button
            {
                Content = ChatVisuals.BuildAttachmentChip(attachment),
                FontSize = 11, Padding = new Thickness(6, 3, 6, 3),
                IsEnabled = !session.IsSending
            };
            ToolTipService.SetToolTip(chip, UiLanguage.T("Gönderilmeden önce eki kaldır"));
            chip.Click += (_, _) => { session.DraftAttachments.Remove(attachment); Render(); };
            attachmentStrip.Children.Add(chip);
        }
        var attachmentScroll = new ScrollViewer
        {
            Content = attachmentStrip, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto,
            VerticalScrollBarVisibility = ScrollBarVisibility.Disabled
        };
        Grid.SetRow(attachmentScroll, 2);
        root.Children.Add(attachmentScroll);

        // A three-button vertical toolbar beside a three-line composer.
        // Select All and Paste reduce the amount of keyboard interaction needed
        // with long drafts. Paste NEVER submits the message automatically.
        const double composerHeight = 98;
        var inputRow = new Grid { ColumnSpacing = 6 };
        inputRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        inputRow.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        inputRow.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

        var composerToolbar = new StackPanel
        {
            Orientation = Orientation.Vertical, Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center
        };
        var addAttachment = new Button
        {
            Content = new FontIcon
            {
                Glyph = "\uE16C", FontFamily = new FontFamily("Segoe Fluent Icons"),
                FontSize = 19
            },
            Width = 38, Height = 30, Padding = new Thickness(2),
            IsEnabled = !session.IsSending
        };
        ToolTipService.SetToolTip(addAttachment, UiLanguage.T("Dosya ve resim ekle (en fazla 3 dosya, dosya başına 6 MB)"));
        addAttachment.Click += async (_, _) => await PickAttachmentsAsync(session);
        composerToolbar.Children.Add(addAttachment);

        var input = new TextBox
        {
            PlaceholderText = _signIn.HasAccount ? UiLanguage.T("ChatGPT'ye mesaj yaz...") : UiLanguage.T("Mesaj yaz (demo)..."),
            Text = session.Draft, IsEnabled = !session.IsSending,
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
            Height = composerHeight, MinHeight = composerHeight,
            VerticalAlignment = VerticalAlignment.Stretch
        };
        if (session.IsExplore)
        {
            input.FontFamily = new FontFamily("Segoe UI Variable Text");
            input.FontSize = 16;
        }
        input.TextChanged += (_, _) =>
        {
            if (session.IsSending) return;
            session.Draft = input.Text;
            _draftTimer?.Stop();
            _draftTimer?.Start();
        };
        input.AddHandler(UIElement.KeyDownEvent,
            new KeyEventHandler((_, e) => InputKeyDown(session, input, e)), true);

        var selectTextIcon = CopyIconFactory.CreateSelectText(_darkTheme);
        // A custom vector's explicit stroke does not follow the native
        // disabled FontIcon palette; fade just its paths in Explore.
        if (session.IsExplore && session.IsSending)
            selectTextIcon.Opacity = 0.36;
        var selectAll = new Button
        {
            Content = selectTextIcon,
            Width = 38, Height = 30, Padding = new Thickness(2),
            IsEnabled = !session.IsSending
        };
        ToolTipService.SetToolTip(selectAll, UiLanguage.T("Tüm metni seç (Ctrl+A)"));
        selectAll.Click += (_, _) =>
        {
            input.Focus(FocusState.Programmatic);
            input.SelectAll();
        };
        composerToolbar.Children.Add(selectAll);

        var paste = new Button
        {
            Content = new FontIcon
            {
                Glyph = "\uE77F", FontFamily = new FontFamily("Segoe Fluent Icons"),
                FontSize = 18
            },
            Width = 38, Height = 30, Padding = new Thickness(2),
            IsEnabled = !session.IsSending
        };
        ToolTipService.SetToolTip(paste, UiLanguage.T("Panodaki metni mesaja yapıştır (otomatik göndermez)"));
        paste.Click += async (_, _) =>
        {
            try
            {
                var clipboardContent = Clipboard.GetContent();
                if (!clipboardContent.Contains(StandardDataFormats.Text))
                {
                    ToolTipService.SetToolTip(paste, UiLanguage.T("Panoda yapıştırılacak metin yok"));
                    return;
                }
                var clipboardText = await clipboardContent.GetTextAsync();
                if (session.IsSending || !input.IsEnabled) return;

                // Preserve cursor/selection: selected text is replaced; otherwise
                // paste is inserted at the current caret position.
                var start = Math.Clamp(input.SelectionStart, 0, input.Text.Length);
                var length = Math.Clamp(input.SelectionLength, 0, input.Text.Length - start);
                input.Text = input.Text.Remove(start, length).Insert(start, clipboardText);
                input.Focus(FocusState.Programmatic);
                input.SelectionStart = start + clipboardText.Length;
                input.SelectionLength = 0;
            }
            catch (Exception)
            {
                ToolTipService.SetToolTip(paste, UiLanguage.T("Pano metni okunamadı"));
            }
        };
        composerToolbar.Children.Add(paste);

        Grid.SetColumn(composerToolbar, 0);
        inputRow.Children.Add(composerToolbar);
        if (session.IsSending)
        {
            // Replace BOTH the input editor and Send button with a single
            // passive panel, spanning the entire remaining composer width.
            // The three toolbar controls remain visible but disabled.
            var waitingPanel = new Border
            {
                Height = composerHeight,
                MinHeight = composerHeight,
                CornerRadius = new CornerRadius(6),
                BorderThickness = new Thickness(1),
                BorderBrush = _darkTheme
                    ? new SolidColorBrush(Color.FromArgb(255, 100, 113, 131))
                    : new SolidColorBrush(Color.FromArgb(255, 191, 199, 210)),
                Background = _darkTheme
                    ? new SolidColorBrush(Color.FromArgb(255, 39, 47, 60))
                    : new SolidColorBrush(Color.FromArgb(255, 243, 246, 250)),
                Child = new TextBlock
                {
                    Text = UiLanguage.T("Yanıt bekleniyor..."),
                    TextAlignment = TextAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    TextWrapping = TextWrapping.Wrap,
                    FontSize = session.IsExplore ? 16 : 14,
                    Foreground = session.IsExplore
                        ? ColorBrush(59, 78, 100) : ColorBrush(112, 128, 144)
                }
            };
            Grid.SetColumn(waitingPanel, 1);
            Grid.SetColumnSpan(waitingPanel, 2);
            inputRow.Children.Add(waitingPanel);
        }
        else
        {
            Grid.SetColumn(input, 1);
            inputRow.Children.Add(input);
            var send = new Button
            {
                Content = UiLanguage.T("Gönder"),
                Height = composerHeight, MinHeight = composerHeight,
                VerticalAlignment = VerticalAlignment.Stretch
            };
            send.Click += (_, _) => Send(session, input);
            Grid.SetColumn(send, 2);
            inputRow.Children.Add(send);
        }
        var composerArea = new StackPanel { Spacing = 3 };
        composerArea.Children.Add(inputRow);
        if (PlanInUse) composerArea.Children.Add(CreatePlanUsageFooter());
        Grid.SetRow(composerArea, 3);
        root.Children.Add(composerArea);

        return new Border
        {
            Child = root,
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            BorderBrush = ColorBrush(208, 219, 233),
            Background = ColorBrush(255, 255, 255)
        };
    }

    private sealed class ChatSession(int number)
    {
        public string Id { get; set; } = Guid.NewGuid().ToString("N");
        public bool IsExplore { get; set; }
        public int Number { get; } = number;
        public string Nickname { get; set; } = "";
        public string Title => string.IsNullOrWhiteSpace(Nickname)
            ? (IsExplore ? UiLanguage.T("Araştırma ") : UiLanguage.T("Sohbet ")) + Number : Nickname.Trim();
        public string ModelSlug { get; set; } = "";
        public string Draft { get; set; } = "";
        public string Summary { get; set; } = "";
        public string SummaryThroughId { get; set; } = "";
        public int VisibleMessageCount { get; set; } = 150;
        public List<ChatAttachment> DraftAttachments { get; } = new();

        public bool IsSending { get; set; }
        public List<Message> Messages { get; } = new();
    }

    private sealed class Message
    {
        public string Id { get; }
        public string Role { get; set; }
        public string Text { get; set; }
        public Message(string role,string text)
            : this(Guid.NewGuid().ToString("N"), role, text) { }
        public Message(string id,string role,string text)
        {
            Id=id; Role=role; Text=text;
        }
    }
}
