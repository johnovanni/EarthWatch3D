using System.Windows;
using EarthWatch3D.App.ViewModels;
using EarthWatch3D.App.Views;
using EarthWatch3D.Core.Lightning.Mtg;
using EarthWatch3D.Core.Storage;
using GlobeCore.Storage;
using GlobeCore.Wpf.Services;

namespace EarthWatch3D.App.Services;

/// <summary>
/// Opens the app's dialogs modally over the main window. <paramref name="climateDownloadedUtc"/> is when the saved NASA record was
/// downloaded (it reads a file: About calls it off the UI thread).
/// </summary>
public sealed class DialogService(Func<Window?> owner, ISettingsStore<AppSettings> settings, EumetsatCredentialStore credentials,
    Func<EumetsatCredentials, CancellationToken, Task<(EumetsatTestResult, string?)>> test, Action<AppSettings> applied,
    ILinkOpener linkOpener, string dataFolder, Func<DateTime?>? climateDownloadedUtc = null) : IDialogService
{
    public bool ShowSettings()
    {
        var window = new SettingsWindow(new SettingsViewModel(settings, credentials, test, applied));
        if (owner() is { IsLoaded: true } o) window.Owner = o;
        return window.ShowDialog() == true;
    }

    public void ShowAbout()
    {
        var window = CreateAbout();
        if (owner() is { IsLoaded: true } o) window.Owner = o;
        window.ShowDialog();
    }

    public void ShowWelcome()
    {
        var window = CreateWelcome();
        if (owner() is { IsLoaded: true } o) window.Owner = o;
        window.ShowDialog();
    }

    /// <summary>The Welcome window, not yet shown (the <c>--dialog welcome</c> diagnostic shows it without blocking).</summary>
    public WelcomeWindow CreateWelcome() => new(new WelcomeViewModel(settings, this, linkOpener));

    /// <summary>The About window, not yet shown (the <c>--dialog about</c> diagnostic shows it without blocking).</summary>
    public AboutWindow CreateAbout() => new(new AboutViewModel(linkOpener, dataFolder, climateDownloadedUtc: climateDownloadedUtc));
}
