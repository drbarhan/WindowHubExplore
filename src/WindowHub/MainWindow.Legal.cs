// SPDX-License-Identifier: MPL-2.0
using System;
using System.Linq;
using System.Threading.Tasks;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Automation;
using Windows.System;
using Windows.UI;

namespace WindowHub;

public sealed partial class MainWindow
{
    private bool _workspaceStarted, _gateLanguageChosen, _gateThemeChosen, _legalDialogOpen;
    private Microsoft.UI.Dispatching.DispatcherQueueTimer? _releaseTimer;
    private bool _releaseBusy;
    private LocalExploreState.ReleaseCache _releaseState = new();
    private static string L(string tr, string en, string sl) => UiLanguage.Current switch { "tr" => tr, "sl" => sl, _ => en };
    private static string TermsTitle => L("Kullanım Koşulları", "Terms of Use", "Pogoji uporabe");
    private static string PrivacyTitle => L("Gizlilik Bildirimi", "Privacy Notice", "Obvestilo o zasebnosti");
    private static string CloseText => L("Kapat", "Close", "Zapri");
    private static string AboutTitle => L("Hakkında", "About", "O aplikaciji");
    private static string DeveloperTitle => L("Geliştirici Bilgileri", "Developer Information", "Podatki o razvijalcu");
    private async void About_Click(object sender, RoutedEventArgs e) => await ShowAboutAsync();

    private void ShowFirstUse()
    {
        SignInPage.Visibility = Visibility.Collapsed;
        ExploreRoot.Visibility = Visibility.Collapsed;
        HomeButton.Visibility = Visibility.Collapsed;
        StatusText.Visibility = Visibility.Collapsed;
        UsageLimitLink.Visibility = Visibility.Collapsed;
        FirstUsePage.Visibility = Visibility.Visible;
        GateAccept.IsChecked = false;
        UpdateLegalLanguage();
        RefreshReleaseUi();
    }
    private void UpdateLegalLanguage()
    {
        AboutLabel.Text = AboutTitle;
        AutomationProperties.SetName(AboutButton, AboutTitle);
        GateSubtitle.Text = L("Ücretsiz · MPL 2.0 · Açık kaynak hazırlığı", "Free · MPL 2.0 · Open-source release in preparation", "Brezplačno · MPL 2.0 · Odprtokodna izdaja v pripravi");
        GateDescription.Text = L("Bireysel araştırmalar yapmanız ve çocuklarınıza öğrenme sürecinde eşlik etmeniz için geliştirilmiştir.",
            "Designed for your own research and for accompanying your children as they learn.",
            "Zasnovano za vaše raziskovanje in spremljanje otrok pri učenju.");
        GateConsentText.Text = L("Kullanım koşullarını kabul ediyorum ve gizlilik bildirimini okudum. (Zorunlu)",
            "I accept the terms of use and have read the privacy notice. (Required)",
            "Sprejemam pogoje uporabe in sem prebral/-a obvestilo o zasebnosti. (Obvezno)");
        AutomationProperties.SetName(GateAccept, GateConsentText.Text);
        GateTerms.Content = TermsTitle;
        GatePrivacy.Content = PrivacyTitle;
        GateContinue.Content = L("Devam Et", "Continue", "Nadaljuj");
        GateError.Text = L("Kabul kaydedilemedi. Yeniden deneyin.", "Acceptance could not be saved. Try again.", "Sprejetja ni bilo mogoče shraniti. Poskusite znova.");
        if (_workspaceStarted) UpdateConnectionUi(preserveFeedback: true);
    }
    private void GateAccept_Changed(object sender, RoutedEventArgs e)
    {
        if (GateContinue is not null) GateContinue.IsEnabled = GateAccept.IsChecked == true;
    }
    private void GateContinue_Click(object sender, RoutedEventArgs e)
    {
        if (GateAccept.IsChecked != true || _workspaceStarted) return;
        if (!LocalExploreState.TryAccept()) { GateError.Visibility = Visibility.Visible; return; }
        GateError.Visibility = Visibility.Collapsed;
        BeginAcceptedWorkspace();
    }
    private async void GateTerms_Click(object sender, RoutedEventArgs e) => await ShowLegalAsync(TermsTitle, LegalResources.Localized("TERMS", UiLanguage.Current));
    private async void GatePrivacy_Click(object sender, RoutedEventArgs e) => await ShowLegalAsync(PrivacyTitle, LegalResources.Localized("PRIVACY", UiLanguage.Current));

    private ContentDialog LocalDialog(string title, object content) => new()
    {
        Title = title, Content = content, XamlRoot = RootHost.XamlRoot,
        RequestedTheme = RootHost.RequestedTheme, CloseButtonText = CloseText
    };
    private static TextBlock Centered(string text, double size) => new()
    {
        Text = text, TextAlignment = TextAlignment.Center, TextWrapping = TextWrapping.Wrap, FontSize = size
    };
    private static TextBox DocumentEditor() => new()
    {
        FontSize = 12, IsReadOnly = true, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap,
        Height = 355, MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Stretch,
        HorizontalContentAlignment = HorizontalAlignment.Stretch
    };
    private async Task ShowLegalAsync(string title, string name)
    {
        if (_legalDialogOpen || RootHost.XamlRoot is null) return;
        _legalDialogOpen = true;
        try
        {
            var box = DocumentEditor();
            ScrollViewer.SetVerticalScrollBarVisibility(box, ScrollBarVisibility.Auto);
            ScrollViewer.SetHorizontalScrollBarVisibility(box, ScrollBarVisibility.Disabled);
            box.Text = LegalResources.Display(name);
            await LocalDialog(title, box).ShowAsync();
        }
        finally { _legalDialogOpen = false; }
    }
    private async Task ShowNoticesAsync()
    {
        if (_legalDialogOpen || RootHost.XamlRoot is null) return;
        _legalDialogOpen = true;
        try
        {
            var panel = new StackPanel { Spacing = 8 };
            var intro = L("Paket envanteri ve özgün belgeler (23)", "Package inventory and original documents (23)", "Popis paketov in izvirni dokumenti (23)");
            var names = new[] { "THIRD-PARTY-NOTICES.md" }.Concat(LegalResources.OriginalNotices()).ToArray();
            var choose = new ComboBox { HorizontalAlignment = HorizontalAlignment.Stretch, MaxDropDownHeight = 260 };
            foreach (var name in names) choose.Items.Add(name == names[0] ? intro : name["licenses/".Length..]);
            var editor = DocumentEditor();
            ScrollViewer.SetVerticalScrollBarVisibility(editor, ScrollBarVisibility.Auto);
            ScrollViewer.SetHorizontalScrollBarVisibility(editor, ScrollBarVisibility.Disabled);
            var raw = new CheckBox { Content = L("Özgün biçimi göster", "Show original format", "Prikaži izvirno obliko") };
            void LoadSelected()
            {
                if (choose.SelectedIndex < 0) return;
                var name = names[choose.SelectedIndex];
                editor.Text = raw.IsChecked == true ? LegalResources.Read(name) : LegalResources.Display(name);
                editor.Select(0, 0);
            }
            choose.SelectionChanged += (_, _) => LoadSelected();
            raw.Checked += (_, _) => LoadSelected();
            raw.Unchecked += (_, _) => LoadSelected();
            panel.Children.Add(choose); panel.Children.Add(raw); panel.Children.Add(editor);
            choose.SelectedIndex = 0;
            await LocalDialog(L("Üçüncü taraf lisansları", "Third-party licenses", "Licence tretjih oseb"), panel).ShowAsync();
        }
        finally { _legalDialogOpen = false; }
    }
    private async Task ShowAboutAsync()
    {
        if (!_workspaceStarted || _legalDialogOpen || RootHost.XamlRoot is null) return;
        _legalDialogOpen = true;
        string? selected = null;
        var panel = new StackPanel { Spacing = 7 };
        panel.Children.Add(Centered("WindowHub Explore", 22));
        panel.Children.Add(Centered(App.DisplayTitle.Replace("WindowHub Explore ", ""), 13));
        panel.Children.Add(Centered("© 2026 · Mozilla Public License 2.0 (MPL-2.0)", 12));
        var dialog = LocalDialog(AboutTitle, panel);
        void Add(string key, string caption, string glyph)
        {
            var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            line.Children.Add(new FontIcon { Glyph = glyph, FontFamily = new FontFamily("Segoe Fluent Icons"), FontSize = 13 });
            line.Children.Add(new TextBlock { Text = caption, FontSize = 13 });
            var button = new Button { Content = line, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left };
            button.Click += (_, _) => { selected = key; dialog.Hide(); };
            panel.Children.Add(button);
        }
        Add("developer", DeveloperTitle, "\uE77B");
        Add("source", L("Kaynak kodu", "Source code", "Izvorna koda"), "\uE943");
        Add("license", L("Uygulama lisansı", "Application license", "Licenca aplikacije"), "\uE8A5");
        Add("notices", L("Üçüncü taraf lisansları", "Third-party licenses", "Licence tretjih oseb"), "\uE8F1");
        Add("terms", TermsTitle, "\uE8A5");
        Add("privacy", PrivacyTitle, "\uEA18");
        try { await dialog.ShowAsync(); }
        finally { _legalDialogOpen = false; }
        switch (selected)
        {
            case "developer":
                await ShowDeveloperAsync();
                break;
            case "source":
                // Latest binary metadata is not proof of corresponding source publication.
                var sourceDialog = LocalDialog(L("Kaynak kodu", "Source code", "Izvorna koda"),
                    Centered(L("Resmî depo: github.com/drbarhan/WindowHubExplore. Bu sürümün kaynak yayını ayrıca doğrulanmalıdır.",
                        "Official repository: github.com/drbarhan/WindowHubExplore. Corresponding source publication for this version must be verified separately.",
                        "Uradni repozitorij: github.com/drbarhan/WindowHubExplore. Objavo ustrezne izvorne kode je treba preveriti posebej."), 13));
                sourceDialog.PrimaryButtonText = L("Depoyu aç", "Open repository", "Odpri repozitorij");
                _legalDialogOpen = true;
                try
                {
                    if (await sourceDialog.ShowAsync() == ContentDialogResult.Primary)
                        await Launcher.LaunchUriAsync(new Uri("https://github.com/drbarhan/WindowHubExplore"));
                }
                finally { _legalDialogOpen = false; }
                break;
            case "license": await ShowLegalAsync(L("Uygulama lisansı", "Application license", "Licenca aplikacije"), "LICENSE"); break;
            case "notices": await ShowNoticesAsync(); break;
            case "terms": await ShowLegalAsync(TermsTitle, LegalResources.Localized("TERMS", UiLanguage.Current)); break;
            case "privacy": await ShowLegalAsync(PrivacyTitle, LegalResources.Localized("PRIVACY", UiLanguage.Current)); break;
        }
    }

    private async Task ShowDeveloperAsync()
    {
        if (!_workspaceStarted || _legalDialogOpen || RootHost.XamlRoot is null) return;
        _legalDialogOpen = true;
        ContentDialogResult result;
        try
        {
            var panel = new StackPanel { Spacing = 8, HorizontalAlignment = HorizontalAlignment.Stretch };
            panel.Children.Add(new FontIcon { Glyph = "\uE77B", FontFamily = new FontFamily("Segoe Fluent Icons"), FontSize = 25, HorizontalAlignment = HorizontalAlignment.Center });
            panel.Children.Add(Centered("Barhan Pekel", 19));
            panel.Children.Add(Centered(L("WindowHub Explore geliştiricisi", "WindowHub Explore developer", "Razvijalec aplikacije WindowHub Explore"), 12));
            void AddLink(string caption, string address)
            {
                panel.Children.Add(Centered(caption, 12));
                var link = new HyperlinkButton
                {
                    Content = address,
                    NavigateUri = new Uri("https://" + address),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    FontSize = 12
                };
                panel.Children.Add(link);
            }
            AddLink(L("Geliştirici GitHub profili", "Developer GitHub profile", "Profil razvijalca na GitHubu"), "github.com/drbarhan");
            AddLink(L("WindowHub Explore proje adresi", "WindowHub Explore project", "Projekt WindowHub Explore"), "github.com/drbarhan/WindowHubExplore");
            var dialog = LocalDialog(DeveloperTitle, panel);
            dialog.CloseButtonText = L("Geri dön", "Back", "Nazaj");
            result = await dialog.ShowAsync();
        }
        finally { _legalDialogOpen = false; }
        if (!_windowClosed && result == ContentDialogResult.None) await ShowAboutAsync();
    }

    private void StartReleaseSchedule()
    {
        _releaseTimer = DispatcherQueue.CreateTimer();
        _releaseTimer.Interval = TimeSpan.FromMinutes(1);
        _releaseTimer.IsRepeating = true;
        _releaseTimer.Tick += async (_, _) => await CheckPublicReleaseAsync(false);
        _releaseTimer.Start();
        _ = CheckPublicReleaseAsync(false);
    }
    private bool HasUpdate => _publishedVersion is not null && typeof(App).Assembly.GetName().Version is { } current &&
        ExploreReleaseInfo.IsNewer(_publishedVersion, current);
    private void UpdateReleaseButton(bool active)
    {
        UpdateButton.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
        UpdateButton.IsEnabled = !_releaseBusy;
        UpdateNotice.Text = HasUpdate ? L("Yeni sürüm mevcut", "New version available", "Na voljo je nova različica")
            : _releaseBusy ? L("Kontrol ediliyor…", "Checking…", "Preverjanje…") : L("Güncelleme", "Update", "Posodobitev");
        UpdateGlyph.Glyph = HasUpdate ? "\uE896" : "\uE72C";
        UpdateButton.Foreground = HasUpdate ? new SolidColorBrush(_darkTheme ? Color.FromArgb(255, 128, 220, 150) : Color.FromArgb(255, 0, 110, 50)) : SignatureBrush();
        AutomationProperties.SetName(UpdateButton, UpdateNotice.Text);
    }
    private async void Update_Click(object sender, RoutedEventArgs e)
    {
        if (!_workspaceStarted || _releaseBusy || _legalDialogOpen) return;
        if (HasUpdate) await ShowUpdateResultAsync(ExploreReleaseInfo.CheckStatus.Valid);
        else await CheckPublicReleaseAsync(true);
    }
    private async Task CheckPublicReleaseAsync(bool manual)
    {
        if (!_workspaceStarted || _windowClosed || _releaseBusy) return;
        var now = DateTimeOffset.UtcNow;
        if (!manual && !ExploreReleaseInfo.IsDue(now, _releaseState.LastSuccess, _releaseState.LastAttempt)) return;
        _releaseBusy = true;
        RefreshReleaseUi();
        try
        {
            var result = await ExploreReleaseInfo.CheckAsync(_releaseCheckCancellation.Token);
            if (_windowClosed) return;
            var completed = DateTimeOffset.UtcNow;
            _releaseState = result.Status switch
            {
                ExploreReleaseInfo.CheckStatus.Valid => new(completed, completed, result.Latest!.ToString(3)),
                ExploreReleaseInfo.CheckStatus.NoAccessibleRelease => new(completed, completed, null),
                _ => _releaseState with { LastAttempt = completed }
            };
            _publishedVersion = _releaseState.Latest;
            LocalExploreState.SaveRelease(_releaseState);
            if (manual) await ShowUpdateResultAsync(result.Status);
        }
        finally { _releaseBusy = false; if (!_windowClosed) RefreshReleaseUi(); }
    }
    private async Task ShowUpdateResultAsync(ExploreReleaseInfo.CheckStatus status)
    {
        if (_windowClosed || _legalDialogOpen || RootHost.XamlRoot is null) return;
        _legalDialogOpen = true;
        try
        {
            var current = typeof(App).Assembly.GetName().Version!.ToString(3);
            var text = status switch
            {
                ExploreReleaseInfo.CheckStatus.Valid when HasUpdate =>
                    L("Mevcut sürüm: v", "Installed version: v", "Nameščena različica: v") + current + "\n" +
                    L("Yeni sürüm: v", "New version: v", "Nova različica: v") + _publishedVersion!.ToString(3),
                ExploreReleaseInfo.CheckStatus.Valid => L("Uygulamanız güncel.", "Your application is up to date.", "Aplikacija je posodobljena."),
                ExploreReleaseInfo.CheckStatus.NoAccessibleRelease => L("Henüz erişilebilir bir yayın bulunamadı.", "No accessible release was found.", "Dostopna izdaja ni bila najdena."),
                _ => L("Güncelleme kontrolü tamamlanamadı. Bağlantınızı kontrol edin.", "Update check could not be completed. Check your connection.", "Preverjanja posodobitve ni bilo mogoče dokončati. Preverite povezavo.")
            };
            var dialog = LocalDialog(L("Güncelleme", "Update", "Posodobitev"), Centered(text, 14));
            if (status == ExploreReleaseInfo.CheckStatus.Valid && HasUpdate)
                dialog.PrimaryButtonText = L("İndirme sayfasını aç", "Open download page", "Odpri stran za prenos");
            if (await dialog.ShowAsync() == ContentDialogResult.Primary)
                await Launcher.LaunchUriAsync(ExploreReleaseInfo.ReleasesPage);
        }
        finally { _legalDialogOpen = false; }
    }
}
