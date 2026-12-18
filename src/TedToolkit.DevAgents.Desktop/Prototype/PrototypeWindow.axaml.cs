using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;

using Avalonia.Threading;

using SukiUI.Controls;

namespace TedToolkit.DevAgents.Desktop.Prototype;

internal sealed partial class PrototypeWindow : SukiWindow
{
    private PrototypeViewModel? _viewModel;

    private ObservableCollection<PrototypeMessage>? _conversation;

    public PrototypeWindow()
    {
        InitializeComponent();
        Opened += OnWindowOpened;
        Closed += OnWindowClosed;
    }

    private void OnWindowOpened(object? sender, EventArgs e)
    {
        if (DataContext is not PrototypeViewModel model)
        {
            return;
        }

        _viewModel = model;
        model.PropertyChanged += OnViewModelChanged;
        AttachConversation();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(PrototypeViewModel.ChatMessages))
        {
            return;
        }

        AttachConversation();
    }

    private void AttachConversation()
    {
        if (_conversation is not null)
        {
            _conversation.CollectionChanged -= OnConversationChanged;
        }

        _conversation = _viewModel?.ChatMessages;
        if (_conversation is not null)
        {
            _conversation.CollectionChanged += OnConversationChanged;
        }

        Dispatcher.UIThread.Post(ChatScroll.ScrollToEnd, DispatcherPriority.Background);
    }

    private void OnConversationChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (ChatScroll.Offset.Y < ChatScroll.Extent.Height - ChatScroll.Viewport.Height - 28)
        {
            return;
        }

        Dispatcher.UIThread.Post(ChatScroll.ScrollToEnd, DispatcherPriority.Background);
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        if (_viewModel is not null)
        {
            _viewModel.PropertyChanged -= OnViewModelChanged;
        }

        if (_conversation is null)
        {
            return;
        }

        _conversation.CollectionChanged -= OnConversationChanged;
    }
}