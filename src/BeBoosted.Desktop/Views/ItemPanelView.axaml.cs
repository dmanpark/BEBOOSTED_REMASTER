using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using BeBoosted.Desktop.ViewModels;

namespace BeBoosted.Desktop.Views;

/// <summary>
/// The item panel's fields commit on Enter or when they lose focus. Escape is left to the
/// shell, which commits what was typed as losing focus would, then closes the panel (it stays
/// open when a commit reports an error).
/// </summary>
public partial class ItemPanelView : UserControl
{
    public ItemPanelView() => InitializeComponent();

    private ItemPanelViewModel? Panel => DataContext as ItemPanelViewModel;

    private void OnTitleKeyDown(object? sender, KeyEventArgs e) => OnEnter(e, panel => panel.CommitTitle());

    private void OnTitleLostFocus(object? sender, RoutedEventArgs e) => Panel?.CommitTitle();

    private void OnNumberKeyDown(object? sender, KeyEventArgs e) => OnEnter(e, panel => panel.CommitNumber());

    private void OnNumberLostFocus(object? sender, RoutedEventArgs e) => Panel?.CommitNumber();

    private void OnSpecKeyDown(object? sender, KeyEventArgs e) => OnEnter(e, panel => panel.CommitSpec());

    private void OnSpecLostFocus(object? sender, RoutedEventArgs e) => Panel?.CommitSpec();

    private void OnEnter(KeyEventArgs e, Action<ItemPanelViewModel> commit)
    {
        if (e.Key != Key.Enter || Panel is not { } panel)
        {
            return;
        }

        e.Handled = true;
        commit(panel);
    }
}
