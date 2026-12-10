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
    private IInputElement? _rightDrawerReturnFocus;
    private bool _rightDrawerHandOver;
    private LedgerRowViewModel? _focusedLedgerRow;
    private Key? _keyOnLedgerRow;
    private (CalendarBlockId Id, DateOnly Date)? _deskInvoker;
    private IInputElement? _toastReturnFocus;
    private Key? _keyOnToastDismiss;
    private bool _toastButtonClicked;
    private readonly DispatcherTimer _failureBarTimer;

    /// <summary>Whether the failure bar's fade timer is currently running.</summary>
    internal bool IsFailureBarTimerRunning => _failureBarTimer.IsEnabled;

    /// <summary>Whether the window still holds where focus was before it entered the undo toast.</summary>
    internal bool HoldsWhereFocusCameFromIntoTheToast => _toastReturnFocus is not null;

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
        // there, the first control of the section showing, never a hidden title. When the session
        // ledger takes its place, focus is the ledger's to give, and so is the invoker.
        HorizonDrawer.PropertyChanged += (_, e) =>
        {
            if (e.Property != IsVisibleProperty)
            {
                return;
            }

            if (e.NewValue is true)
            {
                TakeRightDrawerInvoker();
                PostFocus(FocusIntoHorizon);
                return;
            }

            if (HandsOverToTheOtherRightDrawer(DataContext is ShellViewModel { IsLedgerOpen: true }))
            {
                return;
            }

            var invoker = _rightDrawerReturnFocus as Control;
            _rightDrawerReturnFocus = null;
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
        // so otherwise focus goes to the first control of the section showing. When the Horizon
        // takes its place, focus is the Horizon's to give, and so is the invoker.
        LedgerDrawer.PropertyChanged += (_, e) =>
        {
            if (e.Property != IsVisibleProperty)
            {
                return;
            }

            if (e.NewValue is true)
            {
                TakeRightDrawerInvoker();
                PostFocus(() => FocusLedgerRowAt(0));
                return;
            }

            if (HandsOverToTheOtherRightDrawer(DataContext is ShellViewModel { IsHorizonOpen: true }))
            {
                return;
            }

            var invoker = _rightDrawerReturnFocus as Control;
            _rightDrawerReturnFocus = null;
            Dispatcher.UIThread.Post(() =>
            {
                if (invoker is { IsLoaded: true, IsEffectivelyVisible: true } && invoker.Focus())
                {
                    return;
                }

                FirstFocusable(SectionHost)?.Focus();
            });
        };

        // Which row's Undo has focus. Kept until focus goes elsewhere, so it is still known once
        // that Undo has left with its row: focus is then on nothing, and no focus event says so.
        AddHandler(
            GotFocusEvent,
            (_, e) => _focusedLedgerRow = e.Source is Button { Name: "LedgerRowUndo", DataContext: LedgerRowViewModel row }
                ? row
                : null,
            RoutingStrategies.Bubble,
            handledEventsToo: true);

        // The key down on a row's Undo, until it comes up. Enter presses the Undo on its key-down,
        // so when that takes the row away the key is still down, and its repeats are coming.
        AddHandler(
            KeyDownEvent,
            (_, e) => _keyOnLedgerRow = e.Source is Button { Name: "LedgerRowUndo" } ? e.Key : null,
            RoutingStrategies.Tunnel,
            handledEventsToo: true);
        AddHandler(
            KeyUpEvent,
            (_, e) =>
            {
                if (e.Key == _keyOnLedgerRow)
                {
                    _keyOnLedgerRow = null;
                }
            },
            RoutingStrategies.Tunnel,
            handledEventsToo: true);

        // One press undoes one change: the second press of a double click on a row's Undo presses
        // nothing. The first click's row has left by then, and the next row's Undo, at the same
        // place in its row, has slid under the pointer. Handled in the tunnel, before the button.
        LedgerDrawer.AddHandler(
            PointerPressedEvent,
            (_, e) =>
            {
                if (e.ClickCount > 1
                    && (e.Source as Visual)?.FindAncestorOfType<Button>(includeSelf: true) is { Name: "LedgerRowUndo" })
                {
                    e.Handled = true;
                }
            },
            RoutingStrategies.Tunnel);

        // D on a focused session row or block opens its Desk.
        AddHandler(KeyDownEvent, OnDeskKeyDown, RoutingStrategies.Bubble);

        // A chip's × takes focus on press and then disappears with its chip; the typing
        // goes on in the input of the state it was pressed in.
        ComposerHints.AddHandler(Button.ClickEvent, (_, _) => ReturnFocusAfterDismiss(ComposerInput));
        ChatHints.AddHandler(Button.ClickEvent, (_, _) => ReturnFocusAfterDismiss(ChatInput));

        // Where focus was before it entered the undo toast (its Undo or its ×), so that the × can
        // give it back once the toast has gone.
        AddHandler(
            GotFocusEvent,
            (_, e) =>
            {
                if (IsInTheToast(e.NewFocusedElement) && !IsInTheToast(e.OldFocusedElement))
                {
                    _toastReturnFocus = e.OldFocusedElement;
                }
            },
            RoutingStrategies.Bubble,
            handledEventsToo: true);
        UndoToastDismiss.Click += (_, _) => ReturnFocusFromTheToast();

        // Once the toast hides, by any path (its timer, its Undo, a new toast, its ×), where focus
        // came from is let go. The × reads it in its Click, before its command hides the toast.
        UndoToast.PropertyChanged += (_, e) =>
        {
            if (e.Property == IsVisibleProperty && e.NewValue is false)
            {
                _toastReturnFocus = null;
            }
        };

        // The key going down on the toast's ×, while that key-down routes: Enter presses × on its
        // key-down, so when that hides the toast the key is still down, and its repeats are coming.
        // It is recorded in the tunnel and let go at the end of the same key-down's bubble, so it
        // never outlives the press that can click (re-review N3): a key-up the window never sees
        // (Alt held on ×, then Alt+Tab away) leaves nothing behind for a later click to wait on.
        // Space presses on its key-up, after this, so × takes the plain path for it, as for a click.
        AddHandler(
            KeyDownEvent,
            (_, e) => _keyOnToastDismiss = ReferenceEquals(e.Source, UndoToastDismiss) ? e.Key : null,
            RoutingStrategies.Tunnel,
            handledEventsToo: true);
        AddHandler(
            KeyDownEvent,
            (_, _) => _keyOnToastDismiss = null,
            RoutingStrategies.Bubble,
            handledEventsToo: true);

        // One press does one thing, as on a ledger row's Undo: once a click on the toast's × or Undo
        // has taken effect, the rest of that click sequence (the second press of a double click)
        // reaches nothing, wherever it lands. By then the toast has gone, and what it covered is
        // under the pointer. The ledger stops its second press on the drawer, at its own Undo; this
        // one is at the window, since it can land anywhere. Handled in the tunnel, before anything
        // under the pointer sees it. A later single press resets it and works as normal.
        UndoToast.AddHandler(Button.ClickEvent, (_, _) => _toastButtonClicked = true);
        AddHandler(
            PointerPressedEvent,
            (_, e) =>
            {
                if (e.ClickCount > 1 && _toastButtonClicked)
                {
                    e.Handled = true;
                    return;
                }

                _toastButtonClicked = false;
            },
            RoutingStrategies.Tunnel);

        DataContextChanged += (_, _) =>
        {
            if (DataContext is not ShellViewModel shell)
            {
                return;
            }

            // A ledger row leaving the list with focus on its Undo, by any path.
            shell.Ledger.Rows.CollectionChanged += (_, args) => OnLedgerRowsChanged(args);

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
    /// Closing the window keeps what a Writing section's editor holds (final review I3). Best
    /// effort: the close is never cancelled or held, whatever the save does; a failed save is
    /// reported and logged by the guard as any other is.
    /// </summary>
    protected override void OnClosing(WindowClosingEventArgs e)
    {
        (DataContext as ShellViewModel)?.SaveBeforeClosing();
        base.OnClosing(e);
    }

    /// <summary>
    /// Button raises Click before it runs its Command, so the focus move is posted: the
    /// dismissal (which removes the chip and its button) runs first, then the input gets
    /// focus back with its text untouched.
    /// </summary>
    private static void ReturnFocusAfterDismiss(TextBox input)
        => Dispatcher.UIThread.Post(() => input.Focus());

    // ---- The undo toast ----

    private bool IsInTheToast(IInputElement? element)
        => element is Visual visual && (ReferenceEquals(visual, UndoToast) || UndoToast.IsVisualAncestorOf(visual));

    /// <summary>
    /// The toast's × is hiding the toast (H7), which clears focus inside it. Button raises Click
    /// before it runs its Command, so focus is still where it was: when it is inside the toast (on
    /// the ×, by a key or by the press that clicked it), it goes back to where it was before it
    /// entered the toast, when that is still there and showing, else to the first control of the
    /// section showing (the right-hand drawers' fallback). The move is posted, to run once the toast
    /// has gone. Focus anywhere else stays where it is. When a key on × pressed it (Enter presses on
    /// its key-down), focus moves only once that key comes up, and until then its repeats reach
    /// nothing, as on a ledger row's Undo: H2b's wait, <see cref="KeyReleaseWait"/>. If focus has gone
    /// somewhere by then, it is left there.
    /// </summary>
    private void ReturnFocusFromTheToast()
    {
        var returnTo = _toastReturnFocus as Control;
        _toastReturnFocus = null;
        var key = _keyOnToastDismiss;
        _keyOnToastDismiss = null;
        if (!IsInTheToast(FocusManager?.GetFocusedElement()))
        {
            return;
        }

        bool GiveItBack()
            => (returnTo is { IsLoaded: true, IsEffectivelyVisible: true } && returnTo.Focus())
                || FirstFocusable(SectionHost)?.Focus() == true;

        if (key is { } held)
        {
            KeyReleaseWait.Start(this, held, () => PostFocus(() => !KeyReleaseWait.FocusIsNowhere(this) || GiveItBack()));
        }
        else
        {
            PostFocus(GiveItBack);
        }
    }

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

    /// <summary>
    /// A right-hand drawer (the Horizon or the session ledger) opening: what focus goes back to when
    /// it closes. When it takes the other's place, the other's invoker is kept, so closing it
    /// returns focus to where the person was before the first of them opened.
    /// </summary>
    private void TakeRightDrawerInvoker()
    {
        if (_rightDrawerHandOver)
        {
            _rightDrawerHandOver = false;
            return;
        }

        _rightDrawerReturnFocus = FocusManager?.GetFocusedElement();
    }

    /// <summary>
    /// A right-hand drawer closing: true when the other one is opening in its place (the shell
    /// closes one as it opens the other), and then focus and the invoker are the other's to keep.
    /// </summary>
    private bool HandsOverToTheOtherRightDrawer(bool otherIsOpening)
    {
        _rightDrawerHandOver = otherIsOpening;
        return otherIsOpening;
    }

    /// <summary>
    /// When the row whose Undo has focus leaves the list, by any path (its own Undo, Ctrl+Z, the
    /// toast's Undo, a prune, the trim at fifty), focus goes to the row now in its place, the one
    /// before it, or the close control once the list is empty. When a key on that Undo took the
    /// row away (Enter presses it on its key-down), focus moves only once that key comes up, and
    /// until then its repeats reach nothing: H2b's wait, <see cref="KeyReleaseWait"/>.
    /// </summary>
    private void OnLedgerRowsChanged(NotifyCollectionChangedEventArgs args)
    {
        if (args.Action != NotifyCollectionChangedAction.Remove
            || _focusedLedgerRow is not { } focused
            || args.OldItems?.Contains(focused) != true
            || !LedgerDrawer.IsEffectivelyVisible)
        {
            return;
        }

        _focusedLedgerRow = null;
        var index = args.OldStartingIndex;
        if (_keyOnLedgerRow is { } key)
        {
            _keyOnLedgerRow = null;
            KeyReleaseWait.Start(this, key, () => FocusLedgerRowOnceLost(index));
        }
        else
        {
            FocusLedgerRowOnceLost(index);
        }
    }

    /// <summary>The ledger's row at <paramref name="index"/>, unless the drawer has closed or focus has gone somewhere since.</summary>
    private void FocusLedgerRowOnceLost(int index)
        => PostFocus(() => !LedgerDrawer.IsEffectivelyVisible
            || !KeyReleaseWait.FocusIsNowhere(this)
            || FocusLedgerRowAt(index));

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
