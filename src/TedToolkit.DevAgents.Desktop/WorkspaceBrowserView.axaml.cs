using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;

namespace TedToolkit.DevAgents.Desktop;

internal sealed partial class WorkspaceBrowserView : UserControl
{
    public WorkspaceBrowserView()
    {
        InitializeComponent();
    }

    private async void ChooseWorkspace(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model
            || await ChooseFolderAsync("Choose workspace").ConfigureAwait(true) is not { } path)
        {
            return;
        }

        model.RootInput = path;
    }

    private async void ChooseCheckout(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model
            || await ChooseFolderAsync("Choose checkout").ConfigureAwait(true) is not { } path)
        {
            return;
        }

        model.CheckoutInput = path;
    }

    private async void OpenIssue(object? sender, RoutedEventArgs args)
    {
        if (DataContext is not WorkspaceBrowserViewModel model || model.SelectedIssue?.Issue.Url is not { } url
            || url.Scheme != Uri.UriSchemeHttps || !string.Equals(url.Host, "github.com", StringComparison.OrdinalIgnoreCase)
            || TopLevel.GetTopLevel(this) is not { } top)
        {
            return;
        }

        await top.Launcher.LaunchUriAsync(url).ConfigureAwait(true);
    }

    private async Task<string?> ChooseFolderAsync(string title)
    {
        if (TopLevel.GetTopLevel(this)?.StorageProvider is not { CanPickFolder: true, } storage)
        {
            return null;
        }

        var folders = await storage.OpenFolderPickerAsync(new FolderPickerOpenOptions()
        {
            Title = title,
            AllowMultiple = false,
        }).ConfigureAwait(true);
        return folders.Count > 0 ? folders[0].TryGetLocalPath() : null;
    }
}