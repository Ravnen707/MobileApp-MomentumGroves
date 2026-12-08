using Microsoft.Maui.Layouts;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.Data.Supabase;
using static MomentumGroves.Mobile.DTO.TrainingData;

namespace MomentumGroves.Mobile.Views;

internal sealed class TrainingCompletionSection : VerticalStackLayout
{
    private readonly SupabaseTrainingStore _store;
    private readonly Label _week = new() { TextColor = Color.FromArgb("#eef2f1"), FontSize = 14 };
    private readonly Label _status = new() { TextColor = Color.FromArgb("#9ba9ac"), FontSize = 13 };
    private readonly FlexLayout _boxes = new() { Wrap = FlexWrap.Wrap, AlignItems = FlexAlignItems.Stretch };
    private CancellationTokenSource? _read;
    private DateOnly _weekStart;
    private bool _visible, _saving, _refreshAfterSave;

    /// <summary>
    /// Creates the compact dashboard completion section for cloud training.
    /// </summary>
    /// <param name="store">The authenticated Supabase training store.</param>
    public TrainingCompletionSection(SupabaseTrainingStore store)
    {
        _store = store;
        Spacing = 6;
        Margin = new Thickness(0, 0, 0, 12);
        Children.Add(_week);
        Children.Add(_boxes);
        Children.Add(_status);
    }

    /// <summary>
    /// Shows the section and refreshes the current local week.
    /// </summary>
    /// <returns>The completion refresh task.</returns>
    public Task ShowAsync()
    {
        _visible = true;
        return RefreshAsync();
    }

    /// <summary>
    /// Clears the displayed account data and cancels any obsolete read.
    /// </summary>
    public void Hide()
    {
        _visible = false;
        _read?.Cancel();
        _boxes.Children.Clear();
        _status.Text = "";
    }

    /// <summary>
    /// Refreshes the section if the displayed week has rolled over.
    /// </summary>
    /// <returns>The refresh task if the local week changed.</returns>
    public Task RefreshIfWeekChangedAsync()
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        return SupabaseTrainingStore.WeekStart(today) != _weekStart ? RefreshAsync() : Task.CompletedTask;
    }

    /// <summary>
    /// Loads the current dashboard programmes without reloading the training list.
    /// </summary>
    /// <param name="notice">An optional save outcome to display after reconciliation.</param>
    /// <returns>The completion refresh task.</returns>
    public async Task RefreshAsync(string? notice = null)
    {
        if (!_visible)
        {
            return;
        }

        var today = DateOnly.FromDateTime(DateTime.Today);
        var start = SupabaseTrainingStore.WeekStart(today);
        if (start != _weekStart)
        {
            _read?.Cancel();
            _weekStart = start;
            _week.Text = $"{start:ddd, d MMM} – {start.AddDays(6):ddd, d MMM}";
            _boxes.Children.Clear();
            SetStatus("");
        }

        if (_saving)
        {
            _refreshAfterSave = true;
            return;
        }

        if (_read is { IsCancellationRequested: false })
        {
            return;
        }

        using var request = new CancellationTokenSource();
        _read = request;
        _boxes.IsEnabled = false;
        SetStatus(notice ?? "Loading weekly completion…");
        try
        {
            var result = await _store.ReadCompletionAsync(today, request.Token);
            if (request.IsCancellationRequested)
            {
                return;
            }

            _boxes.Children.Clear();
            foreach (var programme in result.Programmes!)
            {
                _boxes.Children.Add(CreateBox(programme, start));
            }

            SetStatus(notice ?? (_boxes.Children.Count == 0 ? "No programmes in the dashboard group." : ""));
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
        }
        catch (Exception exception)
        {
            if (!request.IsCancellationRequested)
            {
                _boxes.Children.Clear();
                SetStatus(exception is DataStoreException ? exception.Message : "Couldn't load weekly completion. Refresh to try again.");
            }
        }
        finally
        {
            if (_read == request)
            {
                _read = null;
                _boxes.IsEnabled = true;
            }
        }
    }

    /// <summary>
    /// Builds a wrapping box with the confirmed completion state for one programme.
    /// </summary>
    /// <param name="programme">The dashboard programme and its confirmed state.</param>
    /// <param name="weekStart">The Monday this box represents.</param>
    /// <returns>The programme's completion box.</returns>
    private Border CreateBox(ProgrammeCompletion programme, DateOnly weekStart)
    {
        var confirmed = programme.Completed == true;
        var checkBox = new CheckBox { IsChecked = confirmed, Color = Color.FromArgb("#67c79c"), VerticalOptions = LayoutOptions.Center };
        SemanticProperties.SetDescription(checkBox, $"Weekly completion for {programme.Title}");
        checkBox.CheckedChanged += async (_, args) =>
        {
            if (args.Value != confirmed)
            {
                checkBox.IsChecked = confirmed;
                await SaveAsync(programme.ProgrammeId, weekStart, args.Value, value =>
                {
                    confirmed = value;
                    checkBox.IsChecked = value;
                });
            }
        };

        var label = new Label
        {
            Text = programme.Title, TextColor = Color.FromArgb("#eef2f1"), FontSize = 14,
            VerticalOptions = LayoutOptions.Center, LineBreakMode = LineBreakMode.CharacterWrap
        };
        var row = new Grid { ColumnDefinitions = { new(GridLength.Star), new(GridLength.Auto) } };
        row.Add(label, 0);
        row.Add(checkBox, 1);
        var box = new Border
        {
            BackgroundColor = Color.FromArgb("#1a2025"), Stroke = Color.FromArgb("#303a40"),
            StrokeShape = new Microsoft.Maui.Controls.Shapes.RoundRectangle { CornerRadius = 8 },
            Padding = new Thickness(8, 0), Margin = new Thickness(0, 0, 6, 6), Content = row
        };
        FlexLayout.SetBasis(box, new FlexBasis(0.47f, true));
        return box;
    }

    /// <summary>
    /// Saves a change and reconciles ambiguous results or a removed programme with the server.
    /// </summary>
    /// <param name="programmeId">The stable dashboard programme ID.</param>
    /// <param name="weekStart">The Monday represented by the checkbox.</param>
    /// <param name="completed">The completion state requested by the user.</param>
    /// <param name="apply">Updates the originating checkbox after confirmation.</param>
    /// <returns>The save and any required refresh task.</returns>
    private async Task SaveAsync(string programmeId, DateOnly weekStart, bool completed, Action<bool> apply)
    {
        if (!_visible || _saving || _read is not null)
        {
            return;
        }

        var today = DateOnly.FromDateTime(DateTime.Today);
        if (SupabaseTrainingStore.WeekStart(today) != weekStart)
        {
            await RefreshAsync();
            return;
        }

        _saving = true;
        _boxes.IsEnabled = false;
        SetStatus("Saving completion…");
        string? notice = null;
        try
        {
            var result = await _store.SaveCompletionAsync(programmeId, today, completed);
            if (result.Status == "missing")
            {
                notice = "This programme is no longer in the dashboard group.";
            }
            else if (_visible && weekStart == _weekStart)
            {
                apply(result.Completed == true);
                SetStatus("");
            }
        }
        catch (Exception)
        {
            notice = "Couldn't confirm the change. Showing the saved state.";
        }
        finally
        {
            _saving = false;
        }

        var refresh = _refreshAfterSave || notice is not null;
        _refreshAfterSave = false;
        if (refresh)
        {
            await RefreshAsync(notice);
        }
        else
        {
            _boxes.IsEnabled = true;
        }
    }

    /// <summary>
    /// Shows feedback only when there is a message for the user.
    /// </summary>
    /// <param name="message">The completion status text.</param>
    private void SetStatus(string message)
    {
        _status.Text = message;
        _status.IsVisible = message.Length > 0;
    }
}
