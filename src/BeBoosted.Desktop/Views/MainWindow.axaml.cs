using System.Collections.Specialized;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using BeBoosted.Desktop.ViewModels;
using BeBoosted.Domain;

namespace BeBoosted.Desktop.Views;

public partial class MainWindow : Window
{
    private IInputElement? _taskEditorReturnFocus;
    private IInputElement? _drawerReturnFocus;
    private IInputElement? _horizonReturnFocus;
    private IInputElement? _ledgerReturnFocus;
    private (CalendarBlockId Id, DateOnly Date)? _deskInvoker;
    private readonly DispatcherTimer _failureBarTimer;

    /// <summary>Whether the failure bar's fade timer is currently running.</summary>
    internal bool IsFailureBarTimerRunning => _failureBarTimer.IsEnabled;

    public MainWindow()
    {
        InitializeComponent();

        // The failure bar fades on its own after DisplaySeconds. A one-shot timer keyed
        // to the first report is the wrong shape: an identical repeated Report() moves
        // FailureNotice's internal _shownAt forward without raising PropertyChanged, so
        // a one-shot timer restarted only on that event would still fire, and clear
        // the bar, at the *original* deadline — dismissing a still-ongoing problem too
        // early instead of honoring the extended window. Instead this runs for as long
        // as a message is showing and lets Tick(DateTimeOffset) decide for itself each
        // time; a moved _shownAt then just works, with no restart signal needed.
        _failureBarTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        _failureBarTimer.Tick += (_, _) => (DataContext as ShellViewModel)?.Failures.Tick(DateTimeOffset.Now);

        // The drawer moves focus into its capture box on open, so close has to give it
        // back (BB-QA-006) — to the exact invoker when it survived, else to the rail
        // toggle, which owns the drawer and always exists.
        InboxDrawer.PropertyChanged += (_, e) =>
        {
            if (e.Property != IsVisibleProperty)
            {
                return;
            }

            if (e.NewValue is true)
            {
                _drawerReturnFocus = FocusManager?.GetFocusedElement();
                Dispatcher.UIThread.Post(() => InboxDrawerContent.FocusCapture());
                return;
            }

            var invoker = _drawerReturnFocus as Control;
            _drawerReturnFocus = null;
            Dispatcher.UIThread.Post(() =>
            {
                if (invoker is { IsLoaded: true, IsEffectivelyVisible: true } && invoker.Focus())
                {
                    return;
                }

                InboxRailToggle.Focus();
            });
        };

        // The Horizon does as the Inbox drawer does: on open, focus moves to its first
        // deadline title (or its close button when it has none); on close, it goes back to the
        // invoker when that survived, else to the header chip that owns the drawer. The chip is
        // on screen only with the Calendar, and the drawer opens over Projects and Settings too:
        // there, the first control of the section showing, never a hidden title.
        HorizonDrawer.PropertyChanged += (_, e) =>
        {
            if (e.Property != IsVisibleProperty)
            {
                return;
            }

            if (e.NewValue is true)
            {
                _horizonReturnFocus = FocusManager?.GetFocusedElement();
                PostFocus(FocusIntoHorizon);
                return;
            }

            var invoker = _horizonReturnFocus as Control;
            _horizonReturnFocus = null;
            Dispatcher.UIThread.Post(() =>
            {
                if (invoker is { IsLoaded: true, IsEffectivelyVisible: true } && invoker.Focus())
                {
                    return;
                }

                var chip = this.GetVisualDescendants().OfType<ToggleButton>()
                    .FirstOrDefault(toggle => toggle.Name == "HorizonChip" && toggle.IsEffectivelyVisible);
                if (chip?.Focus() == true)
                {
                    return;
                }

                FirstFocusable(SectionHost)?.Focus();
            });
        };

        // The session ledger does as the Horizon does: on open, focus moves to the newest row's
        // Undo (or the close control when the list is empty); on close, it goes back to the
        // invoker when that survived. The ledger has no chip of its own (the shortcut opens it),
        // so otherwise focus goes to the first control of the section showing.
        LedgerDrawer.PropertyChanged += (_, e) =>
        {
            if (e.Property != IsVisibleProperty)
            {
                return;
            }

            if (e.NewValue is true)
            {
                _ledgerReturnFocus = FocusManager?.GetFocusedElement();
                PostFocus(() => FocusLedgerRowAt(0));
                return;
            }

            var invoker = _ledgerReturnFocus as Control;
            _ledgerReturnFocus = null;
            Dispatcher.UIThread.Post(() =>
            {
                if (invoker is { IsLoaded: true, IsEffectivelyVisible: true } && invoker.Focus())
                {
                    return;
                }

                FirstFocusable(SectionHost)?.Focus();
            });
        };

        // A row's Undo takes its row away, or keeps it when the undo is refused for a reason that
        // can clear. Either way focus stays in the list: on the row now in that place, the last
        // row, or the close control once the list is empty. Click comes before the command runs,
        // so the move is posted until after it.
        LedgerDrawer.AddHandler(Button.ClickEvent, (_, e) =>
        {
            if (e.Source is Button { Name: "LedgerRowUndo", DataContext: LedgerRowViewModel row }
                && DataContext is ShellViewModel shell)
            {
                var index = shell.Ledger.Rows.IndexOf(row);
                PostFocus(() => !DrawerShowsLedger() || FocusLedgerRowAt(index));
            }
        });

        // D on a focused session row or block opens its Desk.
        AddHandler(KeyDownEvent, OnDeskKeyDown, RoutingStrategies.Bubble);

        // A chip's × takes focus on press and then disappears with its chip; the typing
        // goes on in the input of the state it was pressed in.
        ComposerHints.AddHandler(Button.ClickEvent, (_, _) => ReturnFocusAfterDismiss(ComposerInput));
        ChatHints.AddHandler(Button.ClickEvent, (_, _) => ReturnFocusAfterDismiss(ChatInput));

        DataContextChanged += (_, _) =>
        {
            if (DataContext is not ShellViewModel shell)
            {
                return;
            }

            // The Desk takes focus on open and gives it back to its session on close.
            shell.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(ShellViewModel.ActiveDesk))
                {
                    OnDeskChanged(shell);
                }
            };

            // Initial focus per editor type; closing returns focus to the invoker.
            shell.Calendar.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName is nameof(CalendarViewModel.ActiveTaskEditor))
                {
                    OnEditorSlotsChanged(shell.Calendar);
                }
            };

            // The fade timer runs for exactly as long as a message is showing: started
            // when one appears, stopped the moment it is gone (expiry, Clear(), or
            // navigation) — never self-stopped from inside the timer's own Tick.
            //
            // NOTE: An identical repeated Report() raises no PropertyChanged, by design in
            // FailureNotice — the [ObservableProperty] setter's equality check gates
            // notification before it happens. Therefore, code in this handler is never
            // invoked for an identical repeat, and no window-level test can exercise the
            // "report the same text again" path without also exercising "report once". The
            // real test for repeats resetting the dismiss timer is at zero cost in
            // ViewModels/FailureNoticeTests.cs:47-57, which tests the FailureNotice itself.
            // A test that tried to verify this Start/Stop wiring saw a repeat was deleted
            // for that structural reason, so nobody helpfully restores one.
            shell.Failures.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName != nameof(FailureNotice.Message))
                {
                    return;
                }

                if (shell.Failures.HasMessage)
                {
                    _failureBarTimer.Start();
                }
                else
                {
                    _failureBarTimer.Stop();
                }
            };

            // Returning from a pushed session editor refocuses the launching row.
            shell.Calendar.EditorRowFocusRequested += rowId => Dispatcher.UIThread.Post(() =>
                this.GetVisualDescendants().OfType<WholeTaskEditorView>()
                    .FirstOrDefault()?.FocusRow(rowId));

            // Ctrl+J / ⌘J routes focus to whichever composer surface is showing.
            shell.ComposerFocusRequested += () => Dispatcher.UIThread.Post(() =>
            {
                if (shell.Chat.IsExpanded)
                {
                    ChatInput.Focus();
                }
                else
                {
                    ComposerInput.Focus();
                }
            });

            // Keep the newest exchange visible, and hand focus over on expand.
            shell.Chat.Items.CollectionChanged += (_, args) =>
            {
                if (args.Action is NotifyCollectionChangedAction.Add)
                {
                    Dispatcher.UIThread.Post(() => ChatScroll.ScrollToEnd(), DispatcherPriority.Background);
                }
            };
            shell.Chat.PropertyChanged += (_, args) =>
            {
                if (args.PropertyName == nameof(ChatViewModel.IsExpanded) && shell.Chat.IsExpanded)
                {
                    Dispatcher.UIThread.Post(() => ChatInput.Focus());
                }
            };
        };
    }

    /// <summary>
    /// Button raises Click before it runs its Command, so the focus move is posted: the
    /// dismissal (which removes the chip and its button) runs first, then the input gets
    /// focus back with its text untouched.
    /// </summary>
    private static void ReturnFocusAfterDismiss(TextBox input)
        => Dispatcher.UIThread.Post(() => input.Focus());

    // ---- The Desk ----

    /// <summary>
    /// D opens the Desk for the session row or block that itself holds focus — never for a
    /// text box, a numeric field, a flyout or a button inside the row (those are the event's
    /// source instead), and never with a modifier held.
    /// </summary>
    private void OnDeskKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Handled || e.Key != Key.D || e.KeyModifiers != KeyModifiers.None
            || DataContext is not ShellViewModel { ActiveSort: null, ActiveProjectSort: null } shell
            || shell.Calendar.ActiveTaskEditor is not null)
        {
            return;
        }

        switch (e.Source)
        {
            case CalendarBlockView { DataContext: CalendarBlockViewModel { CanOpenDesk: true } block }:
                block.OpenDeskCommand.Execute(null);
                e.Handled = true;
                return;
            case Border border when border.Classes.Contains("dailyRow")
                && border.DataContext is DailyRowViewModel { CanOpenDesk: true } row:
                row.OpenDeskCommand.Execute(null);
                e.Handled = true;
                return;
        }
    }

    /// <summary>
    /// Opening (or replacing) a Desk moves focus to its checkbox, the bottom bar's first stop.
    /// Closing gives focus back to the session's row or block — found by its identity, since
    /// an outcome recorded on the Desk rebuilds it — or, when it is no longer on screen, to
    /// the list or timeline it lived in.
    /// </summary>
    private void OnDeskChanged(ShellViewModel shell)
    {
        if (shell.ActiveDesk is { } desk)
        {
            _deskInvoker = (desk.BlockId, desk.OccurrenceDate);
            PostFocus(FocusIntoDesk);
            return;
        }

        if (_deskInvoker is not { } invoker)
        {
            return;
        }

        _deskInvoker = null;
        PostFocus(() => RestoreDeskFocus(invoker.Id, invoker.Date));
    }

    private bool FocusIntoDesk()
    {
        if (this.GetVisualDescendants().OfType<DeskView>().FirstOrDefault() is not { IsEffectivelyVisible: true } desk)
        {
            return false;
        }

        var first = desk.GetVisualDescendants().OfType<Control>()
            .FirstOrDefault(control => control.Name == "DeskDoneButton" && control.IsEffectivelyVisible)
            ?? FirstFocusable(desk);
        return first?.Focus() == true;
    }

    private bool RestoreDeskFocus(CalendarBlockId id, DateOnly date)
    {
        var session = this.GetVisualDescendants().OfType<Control>().FirstOrDefault(control =>
            control.IsEffectivelyVisible
            && control switch
            {
                // The Desk is keyed by the occurrence's original date, wherever it is drawn.
                CalendarBlockView { DataContext: CalendarBlockViewModel { IsProposal: false } block }
                    => block.Id == id && block.OriginalDate == date,
                Border border when border.Classes.Contains("dailyRow")
                    => border.DataContext is DailyRowViewModel row && row.BlockId == id && row.OriginalDate == date,
                _ => false,
            });
        if (session?.Focus() == true)
        {
            return true;
        }

        var container = this.GetVisualDescendants().OfType<ScrollViewer>()
            .FirstOrDefault(scroller => scroller.Name is "DailyScroller" or "Scroller" && scroller.IsEffectivelyVisible);
        if (container is not null && (container.Focus() || FirstFocusable(container)?.Focus() == true))
        {
            return true;
        }

        // The Desk left for another section (Open in Projects): its first control, not nowhere.
        return FirstFocusable(SectionHost)?.Focus() == true;
    }

    /// <summary>
    /// The first deadline title, or the close button when the Horizon has no deadlines. The
    /// titles are rebuilt by the reload that opening runs, so until layout makes them this
    /// reports false and <see cref="PostFocus"/> tries again.
    /// </summary>
    private bool FocusIntoHorizon()
        => DataContext is ShellViewModel { Horizon.IsEmpty: true }
            ? HorizonCloseButton.Focus()
            : HorizonDrawerContent.FocusFirstTitle();

    private bool DrawerShowsLedger() => LedgerDrawer.IsEffectivelyVisible;

    /// <summary>
    /// The Undo of the ledger's row at <paramref name="index"/> (or its last row), or the close
    /// control when the list is empty. Rows are made by layout, so until then this reports false
    /// and <see cref="PostFocus"/> tries again.
    /// </summary>
    private bool FocusLedgerRowAt(int index)
        => DataContext is ShellViewModel { Ledger.IsEmpty: true }
            ? LedgerCloseButton.Focus()
            : LedgerDrawerContent.FocusUndoAt(index);

    private static Control? FirstFocusable(Visual within)
        => within.GetVisualDescendants().OfType<Control>()
            .FirstOrDefault(control => control.Focusable && control.IsEffectivelyVisible && control.IsEffectivelyEnabled);

    /// <summary>Focus a control the change has not laid out yet: now, else once more after layout.</summary>
    private void PostFocus(Func<bool> attempt) => Dispatcher.UIThread.Post(() =>
    {
        if (attempt())
        {
            return;
        }

        EventHandler? onLayout = null;
        onLayout = (_, _) =>
        {
            LayoutUpdated -= onLayout;
            attempt();
        };
        LayoutUpdated += onLayout;
    });

    /// <summary>Escape steps out one level: prompt, then a pushed editor, then close.</summary>
    private void OnTaskModalKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && DataContext is ShellViewModel shell)
        {
            shell.Calendar.EscapeTaskEditor();
            e.Handled = true;
        }
    }

    private bool _editorOpen;
    private string? _taskEditorReturnIdentity;

    /// <summary>
    /// A stable invoker identity: originating surface, control role, and the
    /// row's domain id. Accessible names alone collide (duplicate task titles,
    /// one task on several surfaces), so they are never the key on their own.
    /// </summary>
    private static string? InvokerIdentity(Control control)
    {
        var domain = control.DataContext switch
        {
            // The original date, as for a block: two rows of one session can share a day.
            DailyRowViewModel row =>
                $"daily-row:{row.TaskId}:{row.BlockId}:{row.OriginalDate:yyyy-MM-dd}:{row.Kind}",
            // The original date: two occurrences of one session can share a shown date.
            CalendarBlockViewModel block => $"block:{block.Id}:{block.OriginalDate:yyyy-MM-dd}",
            TaskRowViewModel task => $"inbox-task:{task.Task.Id}",
            ProjectTaskRowViewModel projectTask => $"project-task:{projectTask.TaskId}",
            HorizonDeadlineViewModel deadline => $"horizon-deadline:{deadline.TaskId}",
            _ => null,
        };
        if (domain is null)
        {
            return null;
        }

        var surface = control.FindAncestorOfType<UserControl>()?.GetType().Name ?? "window";
        var role = $"{control.GetType().Name}:{control.Name ?? AutomationProperties.GetName(control)}";
        return $"{surface}|{role}|{domain}";
    }

    /// <summary>
    /// The invoker's focus is captured once on closed→open and restored on close;
    /// in-modal transitions (push/return) only move the initial focus. A save
    /// may rebuild the invoking surface, so the capture also keeps the invoker's
    /// domain identity to find the exact replacement control.
    /// </summary>
    private void OnEditorSlotsChanged(CalendarViewModel calendar)
    {
        var open = calendar.ActiveTaskEditor is not null;
        if (open && !_editorOpen)
        {
            _taskEditorReturnFocus = FocusManager?.GetFocusedElement();
            _taskEditorReturnIdentity = _taskEditorReturnFocus is Control invokerControl
                ? InvokerIdentity(invokerControl)
                : null;
        }

        _editorOpen = open;
        if (open)
        {
            var focusName = calendar.ActiveTaskEditor switch
            {
                WholeTaskEditorViewModel => "TaskTitleBox",
                SessionEditorViewModel { Mode: SessionEditorMode.Repeating } => "SessionStartPicker",
                SessionEditorViewModel => "SessionDatePicker",
                _ => "TaskTitleBox",
            };
            Dispatcher.UIThread.Post(() =>
            {
                // A pre-armed prompt owns the initial focus; the editor views
                // send it to the prompt's first action instead.
                var promptActive = calendar.ActiveTaskEditor switch
                {
                    WholeTaskEditorViewModel wholeTask => wholeTask.HasActivePrompt,
                    SessionEditorViewModel session => session.HasActivePrompt,
                    _ => false,
                };
                if (!promptActive)
                {
                    this.GetVisualDescendants().OfType<Control>()
                        .FirstOrDefault(control => control.Name == focusName)
                        ?.Focus();
                }
            });
            return;
        }

        var invoker = _taskEditorReturnFocus as Control;
        var identity = _taskEditorReturnIdentity;
        _taskEditorReturnFocus = null;
        _taskEditorReturnIdentity = null;
        Dispatcher.UIThread.Post(() =>
        {
            if (TryRestoreInvokerFocus(invoker, identity))
            {
                return;
            }

            // The replacement may not have materialized yet — retry after layout.
            EventHandler? onLayout = null;
            onLayout = (_, _) =>
            {
                LayoutUpdated -= onLayout;
                TryRestoreInvokerFocus(invoker, identity);
            };
            LayoutUpdated += onLayout;
        });
    }

    /// <summary>The original instance if it survived, else its exact identity match.</summary>
    private bool TryRestoreInvokerFocus(Control? invoker, string? identity)
    {
        if (invoker is { IsLoaded: true, IsEffectivelyVisible: true })
        {
            return invoker.Focus();
        }

        if (identity is null)
        {
            return invoker is null; // no identity to match: nothing safe to focus
        }

        var replacement = this.GetVisualDescendants().OfType<Control>()
            .FirstOrDefault(control => control.IsEffectivelyVisible
                && InvokerIdentity(control) == identity);
        return replacement?.Focus() == true;
    }
}
