using System.Collections.ObjectModel;
using MomentumGroves.Mobile.DTO.Nutrition;
using MomentumGroves.Mobile.Service.Supabase;
using MomentumGroves.Mobile.ViewModels;
using static MomentumGroves.Mobile.Views.Nutrition.NutritionControls;

namespace MomentumGroves.Mobile.Views.Nutrition;

internal sealed class NutritionLibraryPage : ContentPage
{
    private readonly NutritionLibraryViewModel _model;
    private readonly Func<object, Page> _editor;
    private readonly Entry _query = Field("Search loaded items");
    private readonly Label _status = Text("", true);
    private readonly Button _more;
    private readonly CollectionView _results = new() { SelectionMode = SelectionMode.Single };
    private ObservableCollection<NutritionChoice> _matches = [];
    private CancellationTokenSource? _request;
    private CancellationTokenSource? _debounce;
    private bool _visible;
    private string _filter = "";

    /// <summary>
    /// Builds a paginated, searchable browser for a single library.
    /// </summary>
    /// <param name="store">The nutrition store.</param>
    /// <param name="kind">The library to browse.</param>
    /// <param name="editor">Creates a diary editor for a selected source.</param>
    public NutritionLibraryPage(SupabaseNutritionStore store, NutritionLibraryKind kind, Func<object, Page> editor)
    {
        _model = new(store, kind);
        _editor = editor;
        Title = kind switch { NutritionLibraryKind.Recipes => "Recipes", NutritionLibraryKind.Servings => "Saved servings", _ => "Food library" };
        BackgroundColor = Color.FromArgb("#101417");
        _query.TextChanged += async (_, _) => await SearchAsync();
        _results.ItemsSource = _matches;
        _results.ItemTemplate = new DataTemplate(CreateRow);
        _results.SelectionChanged += async (_, args) =>
        {
            if (args.CurrentSelection.FirstOrDefault() is NutritionChoice choice)
            {
                _results.SelectedItem = null;
                await OpenDetailAsync(choice);
            }
        };
        _more = Action("Load more", LoadAsync);
        var layout = new Grid { Padding = 16, RowSpacing = 8, RowDefinitions = { new(GridLength.Auto), new(GridLength.Star), new(GridLength.Auto) } };
        layout.Add(new VerticalStackLayout { Spacing = 6, Children = { _query, _status } }, 0, 0);
        layout.Add(_results, 0, 1);
        layout.Add(_more, 0, 2);
        Content = layout;
    }

    /// <summary>
    /// Loads the first page when a user opens this library.
    /// </summary>
    protected override async void OnAppearing()
    {
        base.OnAppearing();
        _visible = true;
        if (!_model.Loaded)
        {
            await LoadAsync();
        }
    }

    /// <summary>
    /// Cancels pending page, detail and search work when leaving.
    /// </summary>
    protected override void OnDisappearing()
    {
        _visible = false;
        _request?.Cancel();
        _debounce?.Cancel();
        base.OnDisappearing();
    }

    /// <summary>
    /// Fetches and appends one page on demand.
    /// </summary>
    /// <returns>The page load task.</returns>
    private async Task LoadAsync()
    {
        if (!_visible || _request is { IsCancellationRequested: false } || _model.Loaded && _model.NextCursor is null)
        {
            return;
        }

        using var request = new CancellationTokenSource();
        _request = request;
        _more.IsEnabled = false;
        _status.Text = "Loading…";
        try
        {
            var (items, cursor) = await _model.ReadAsync(request.Token);
            if (request.IsCancellationRequested || !_visible)
            {
                return;
            }

            _model.Apply(items, cursor);
            foreach (var item in items.Where(Matches))
            {
                _matches.Add(item);
            }
            _more.IsVisible = cursor is not null;
            DescribeMatches();
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            // The browser was closed.
        }
        catch (Exception exception)
        {
            if (_visible && !request.IsCancellationRequested)
            {
                _status.Text = Error(exception);
                _more.Text = "Retry";
            }
        }
        finally
        {
            if (_request == request)
            {
                _request = null;
                _more.IsEnabled = true;
            }
        }
    }

    /// <summary>
    /// Debounces local filtering without downloading unrequested pages.
    /// </summary>
    /// <returns>The search task.</returns>
    private async Task SearchAsync()
    {
        _debounce?.Cancel();
        using var request = new CancellationTokenSource();
        _debounce = request;
        try
        {
            await Task.Delay(250, request.Token);
            if (_visible && !request.IsCancellationRequested)
            {
                _filter = _query.Text?.Trim() ?? "";
                _matches = new(_model.Items.Where(Matches));
                _results.ItemsSource = _matches;
                DescribeMatches();
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            // A newer query replaced this search.
        }
        finally
        {
            if (_debounce == request)
            {
                _debounce = null;
            }
        }
    }

    /// <summary>
    /// Checks the current query against the item name and source description.
    /// </summary>
    /// <param name="item">The loaded item.</param>
    /// <returns>Whether the item matches the query.</returns>
    private bool Matches(NutritionChoice item)
    {
        return item.Name.Contains(_filter, StringComparison.OrdinalIgnoreCase) || item.Details.Contains(_filter, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Shows empty results and indicates whether more pages are available.
    /// </summary>
    private void DescribeMatches()
    {
        _status.Text = _matches.Count == 0 ? _model.NextCursor is not null ? "No matches in loaded items. Load more to continue searching." :
            "No matching items." : _model.NextCursor is not null ? "Search covers loaded items. Load more to see more results." : "";
    }

    /// <summary>
    /// Fetches exact recipe or serving data only when its row is selected.
    /// </summary>
    /// <param name="choice">The selected item.</param>
    /// <returns>The detail request and navigation task.</returns>
    private async Task OpenDetailAsync(NutritionChoice choice)
    {
        if (_request is { IsCancellationRequested: false } || !_visible)
        {
            return;
        }

        using var request = new CancellationTokenSource();
        _request = request;
        _status.Text = "Loading details…";
        try
        {
            var source = await _model.ReadDetailAsync(choice, request.Token);
            if (!_visible || request.IsCancellationRequested)
            {
                return;
            }

            if (source is null)
            {
                _status.Text = "This item is no longer available.";
                return;
            }

            DescribeMatches();
            if (source is NutritionFood)
            {
                await Navigation.PushAsync(_editor(source));
            }
            else
            {
                await Navigation.PushAsync(new NutritionSourcePage(source, _editor));
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            // The browser was closed.
        }
        catch (Exception exception)
        {
            if (_visible)
            {
                _status.Text = Error(exception);
            }
        }
        finally
        {
            if (_request == request)
            {
                _request = null;
            }
        }
    }

    /// <summary>
    /// Creates a virtualized row bound to a single library item.
    /// </summary>
    /// <returns>The reusable row layout.</returns>
    private static View CreateRow()
    {
        var title = Text();
        title.SetBinding(Label.TextProperty, nameof(NutritionChoice.Name));
        var details = Text("", true);
        details.SetBinding(Label.TextProperty, nameof(NutritionChoice.Details));
        return new VerticalStackLayout { BackgroundColor = Color.FromArgb("#1a2025"), Padding = 12,
            Margin = new Thickness(0, 0, 0, 8), Children = { title, details } };
    }
}
