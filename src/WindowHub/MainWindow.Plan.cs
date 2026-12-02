// SPDX-License-Identifier: MPL-2.0
using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Windows.System;

namespace WindowHub;

public sealed partial class MainWindow
{
    private static readonly Uri UsageSettings = new("https://chatgpt.com/settings/usage");
    private bool _usageLimitReached, _planNoticeOpen;
    private int _accountGeneration;
    private readonly HashSet<string> _noticeSeenThisRun = new(StringComparer.Ordinal);
    private bool PlanInUse => _workspaceStarted && _sessionVerified && _signIn.HasPlanPermission;

    private async Task ShowPlanNoticeAsync()
    {
        if (_windowClosed || _checkingSavedSession || _loginBusy || !PlanInUse ||
            _planNoticeOpen || _legalDialogOpen || RootHost.XamlRoot is null) return;
        var key = _signIn.PlanNoticeKey;
        if (key is null || _noticeSeenThisRun.Contains(key) || LocalExploreState.IsPlanNoticeSeen(key)) return;
        _planNoticeOpen = true;
        _legalDialogOpen = true;
        try
        {
            var content = new StackPanel { Spacing = 10 };
            content.Children.Add(new TextBlock
            {
                Text = UiLanguage.T("Bu uygulamadaki uygun yapay zekâ istekleri ChatGPT planınızın kullanım hakkından veya izin verdiğiniz kredilerden karşılanır."),
                TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center
            });
            content.Children.Add(new TextBlock
            {
                Text = UiLanguage.T("Kullanımınızı ChatGPT ayarlarından yönetebilirsiniz."),
                TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Center
            });
            content.Children.Add(new HyperlinkButton
            {
                Content = UiLanguage.T("Kullanımı yönet"), NavigateUri = UsageSettings,
                HorizontalAlignment = HorizontalAlignment.Center
            });
            var dialog = LocalDialog(UiLanguage.T("ChatGPT planınız kullanılıyor"), content);
            dialog.CloseButtonText = "";
            dialog.PrimaryButtonText = UiLanguage.T("Anladım");
            dialog.DefaultButton = ContentDialogButton.Primary;
            await dialog.ShowAsync();
            if (!_windowClosed)
            {
                _noticeSeenThisRun.Add(key);
                LocalExploreState.TryMarkPlanNotice(key);
            }
        }
        catch (Exception)
        {
            // A UI or local persistence failure must not block research; retry on next launch.
        }
        finally { _legalDialogOpen = false; _planNoticeOpen = false; }
    }

    private TextBlock CreatePlanUsageFooter()
    {
        var footer = new TextBlock
        {
            FontSize = 12, TextWrapping = TextWrapping.Wrap,
            TextAlignment = TextAlignment.Center,
            Foreground = ColorBrush(102, 117, 134),
            Margin = new Thickness(0, 0, 0, 1)
        };
        footer.Inlines.Add(new Run { Text = UiLanguage.T("ChatGPT planınız kullanılıyor") + " · " });
        var link = new Hyperlink { NavigateUri = UsageSettings };
        link.Inlines.Add(new Run { Text = UiLanguage.T("Kullanımı yönet") });
        footer.Inlines.Add(link);
        return footer;
    }

    private static async Task OpenUsageSettingsAsync()
    {
        try { await Launcher.LaunchUriAsync(UsageSettings); }
        catch { /* No automatic retry or alternative destination. */ }
    }

    private void ApplyInferenceFailure(InferenceFailureKind kind, int generation)
    {
        if (generation != _accountGeneration) return;
        if (kind == InferenceFailureKind.UsageLimit) _usageLimitReached = true;
        else if (kind == InferenceFailureKind.SessionInvalid)
        {
            _usageLimitReached = false;
            _sessionVerified = false;
        }
    }
}
