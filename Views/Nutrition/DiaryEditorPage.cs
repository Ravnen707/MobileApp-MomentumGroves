using System.Globalization;
using System.Text.Json.Nodes;
using MomentumGroves.Mobile.DTO.Nutrition;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.Service;
using MomentumGroves.Mobile.Service.Supabase;
using MomentumGroves.Mobile.ViewModels;
using static MomentumGroves.Mobile.Views.Nutrition.NutritionControls;

namespace MomentumGroves.Mobile.Views.Nutrition;

internal sealed class DiaryEditorPage : ContentPage
{
    private readonly DiaryEditorViewModel _model;
    private readonly Action<DiaryEntry> _confirmed;
    private readonly Action<DiaryDay> _refreshed;
    private readonly VerticalStackLayout _form = new() { Padding = 16, Spacing = 8 };
    private readonly Entry _name = Field("Name");
    private readonly Entry _amount;
    private readonly Editor _notes = new() { Placeholder = "Notes", TextColor = Colors.White, AutoSize = EditorAutoSizeOption.TextChanges };
    private readonly Picker _unit = new() { TextColor = Colors.White, Title = "Measurement unit", ItemsSource = new[] { "g", "ml", "pc" } };
    private readonly Entry[] _basis =
    [
        Field("Calories", Keyboard.Numeric), Field("Protein", Keyboard.Numeric), Field("Carbohydrates", Keyboard.Numeric),
        Field("Fat", Keyboard.Numeric), Field("Fibre (optional)", Keyboard.Numeric)
    ];
    private readonly Label _status = Text("", true);
    private readonly Label _portion = Text();
    private readonly Button _save;
    private readonly Button _review;
    private readonly bool _editableBasis;
    private CancellationTokenSource? _read;
    private bool _visible;
    private bool _submitting;
    private string? _previousRecipeUnit;
    private bool _busy;

    /// <summary>
    /// Builds a diary editor using the original version and full stored entry.
    /// </summary>
    /// <param name="store">The nutrition store.</param>
    /// <param name="date">The immutable diary date for the entry.</param>
    /// <param name="entry">The original entry or new template.</param>
    /// <param name="version">The captured version, or null for a new entry.</param>
    /// <param name="confirmed">Receives the confirmed entry.</param>
    /// <param name="refreshed">Receives refreshed diary data after a failed save.</param>
    public DiaryEditorPage(SupabaseNutritionStore store, DateOnly date, JsonObject entry, string? version,
        Action<DiaryEntry> confirmed, Action<DiaryDay> refreshed)
    {
        _model = new(store, date, entry, version);
        _confirmed = confirmed;
        _refreshed = refreshed;
        Title = version is null ? "Register intake" : "Edit entry";
        BackgroundColor = Color.FromArgb("#101417");
        var item = FirstIngredient(entry);
        var drink = entry["type"]?.ToString() == "drink";
        var servings = entry["ingredientItems"] is JsonArray { Count: 1 } && item?["servingBasis"] is JsonObject;
        var mixed = entry["ingredientItems"] is JsonArray { Count: > 0 } && entry["unit"] is null && !drink;
        _editableBasis = drink || item is null || item["entryMode"]?.ToString() == "manual" &&
            entry["ingredientItems"] is JsonArray { Count: 1 };
        _name.Text = entry["name"]?.ToString();
        _name.MaxLength = 200;
        _notes.Text = entry["notes"]?.ToString();
        var label = drink ? "Volume (ml)" : servings ? "Number of servings" : mixed ? "Portion multiplier" : "Consumed quantity";
        _amount = Field(label, Keyboard.Numeric);
        var amount = servings ? DiaryPortions.Number(item?["servingQuantity"]) ?? 1 :
            mixed ? 1 : DiaryPortions.Number((drink ? entry["ml"] : null) ?? entry["grams"]) ?? 100;
        _amount.Text = amount.ToString(CultureInfo.CurrentCulture);
        var recipeUnit = item?["recipeMeasurementUnit"]?.ToString();
        var recipeSize = entry["ingredientItems"] is JsonArray { Count: 1 } ? DiaryPortions.Number(item?["recipeFinishedWeight"]) : null;
        var convertibleRecipe = recipeSize is > 0 && recipeUnit is "g" or "ml";
        if (convertibleRecipe)
        {
            _unit.ItemsSource = new[] { recipeUnit!, "pc" };
        }
        var originalUnit = entry["unit"]?.ToString() ?? "g";
        _unit.SelectedIndex = Math.Max(0, _unit.ItemsSource.IndexOf(originalUnit));
        _unit.IsEnabled = (_editableBasis || convertibleRecipe) && !drink;
        if (convertibleRecipe)
        {
            _previousRecipeUnit = originalUnit;
            _unit.SelectedIndexChanged += (_, _) => ConvertRecipeAmount(recipeSize!.Value);
        }
        _unit.IsVisible = !drink && !servings && !mixed;
        _form.Children.Add(Text($"{date:d} · {(drink ? "Drink" : "Food")}"));
        _form.Children.Add(Text("Name", true));
        _form.Children.Add(_name);
        _form.Children.Add(Text(label, true));
        _form.Children.Add(_amount);
        _form.Children.Add(_unit);
        if (mixed)
        {
            _form.Children.Add(Text("A multiplier of 1 keeps the quantities in the original meal.", true));
        }
        if (_editableBasis)
        {
            _form.Children.Add(Text(drink ? "Nutrition per 100 ml" : "Nutrition per 100 units"));
            var storedBasis = (drink ? entry["per100ml"] : entry["per100g"] ?? item?["per100g"]) as JsonObject;
            var keys = new[] { "kcal", "protein", "carbs", "fat", "fiber" };
            for (var index = 0; index < keys.Length; index++)
            {
                var value = DiaryPortions.Number(storedBasis?[keys[index]]) ??
                    (storedBasis is null && amount > 0 ? DiaryPortions.Number(entry[keys[index]]) * 100 / amount : null);
                _basis[index].Text = value?.ToString(CultureInfo.CurrentCulture);
                _form.Children.Add(Text(_basis[index].Placeholder!, true));
                _form.Children.Add(_basis[index]);
            }
        }
        _initialBasis = _basis.Select(field => field.Text).ToArray();
        _form.Children.Add(Text("Notes", true));
        _form.Children.Add(_notes);
        _form.Children.Add(Action("Preview portion", PreviewAsync));
        _save = Action("Save entry", SaveAsync, true);
        _review = Action("Refresh and review", ReviewAsync);
        _review.IsVisible = false;
        _form.Children.Add(_save);
        _form.Children.Add(_review);
        _form.Children.Add(_status);
        _form.Children.Add(_portion);
        Content = new ScrollView { Content = _form };
        ShowPortion(entry);
    }

    private readonly string?[] _initialBasis;

    /// <summary>
    /// Enables feedback while the editor is visible.
    /// </summary>
    protected override void OnAppearing()
    {
        base.OnAppearing();
        _visible = true;
    }

    /// <summary>
    /// Keeps the form attached while a submitted write awaits confirmation.
    /// </summary>
    /// <returns>Whether back navigation was handled.</returns>
    protected override bool OnBackButtonPressed()
    {
        return _submitting || base.OnBackButtonPressed();
    }

    /// <summary>
    /// Cancels obsolete review reads while allowing submitted writes to finish.
    /// </summary>
    protected override void OnDisappearing()
    {
        _visible = false;
        _read?.Cancel();
        base.OnDisappearing();
    }

    /// <summary>
    /// Converts the displayed recipe amount between measured units and whole recipe equivalents.
    /// </summary>
    /// <param name="wholeRecipeSize">The measured size of one entire recipe.</param>
    private void ConvertRecipeAmount(double wholeRecipeSize)
    {
        if (_unit.SelectedItem is not string unit || unit == _previousRecipeUnit)
        {
            return;
        }

        _previousRecipeUnit = unit;
        try
        {
            var amount = ReadNumber(_amount)!.Value;
            _amount.Text = (unit == "pc" ? amount / wholeRecipeSize : amount * wholeRecipeSize).ToString("G15", CultureInfo.CurrentCulture);
        }
        catch (MomentumGroves.Mobile.Data.DataStoreException)
        {
            // Leave unfinished numeric input available for correction.
        }
    }

    /// <summary>
    /// Extracts the first ingredient when the entry has a structured breakdown.
    /// </summary>
    /// <param name="entry">The diary entry.</param>
    /// <returns>The first editable ingredient, if any.</returns>
    private static JsonObject? FirstIngredient(JsonObject entry)
    {
        return (entry["ingredientItems"] as JsonArray)?.OfType<JsonObject>().FirstOrDefault();
    }

    /// <summary>
    /// Builds the intended entry while retaining its ID and source fields.
    /// </summary>
    /// <returns>The validated replacement entry.</returns>
    private JsonObject BuildEntry()
    {
        var original = _model.Original;
        var unit = _unit.IsVisible ? _unit.SelectedItem?.ToString() : original["unit"]?.ToString();
        Nutrients? basis = null;
        if (_editableBasis && (_model.Version is null || !_basis.Select(field => field.Text).SequenceEqual(_initialBasis) ||
            _useDraftBasis))
        {
            basis = new(ReadNumber(_basis[0]), ReadNumber(_basis[1]), ReadNumber(_basis[2]), ReadNumber(_basis[3]), ReadNumber(_basis[4], true));
        }
        return DiaryPortions.Edit(original, _name.Text ?? "", _notes.Text ?? "", ReadNumber(_amount)!.Value, unit, basis);
    }

    private bool _useDraftBasis;

    /// <summary>
    /// Renders the nutrition and ingredient breakdown for the proposed amount.
    /// </summary>
    /// <returns>A completed task after rendering.</returns>
    private Task PreviewAsync()
    {
        try
        {
            ShowPortion(BuildEntry());
            _status.Text = "Portion preview";
        }
        catch (Exception exception)
        {
            _status.Text = Error(exception);
        }
        return Task.CompletedTask;
    }

    /// <summary>
    /// Displays stored portion nutrition and ingredient amounts.
    /// </summary>
    /// <param name="entry">The portion to show.</param>
    private void ShowPortion(JsonObject entry)
    {
        var parts = entry["ingredientItems"] is JsonArray items ? DiaryPortions.DescribeIngredients(items) : entry["ingredients"]?.ToString();
        _portion.Text = $"{DiaryPortions.Number(entry["kcal"]):0.#} kcal · Protein {DiaryPortions.Number(entry["protein"]):0.#} g\n" +
            $"Carbs {DiaryPortions.Number(entry["carbs"]):0.#} g · Fat {DiaryPortions.Number(entry["fat"]):0.#} g · " +
            $"Fibre {DiaryPortions.Number(entry["fiber"])?.ToString("0.#") ?? "unknown"}\n{parts}".TrimEnd();
    }

    /// <summary>
    /// Submits the entry once and requires reconciliation after an uncertain result.
    /// </summary>
    /// <returns>The save and navigation task.</returns>
    private async Task SaveAsync()
    {
        if (_busy || _model.Unconfirmed is not null)
        {
            return;
        }

        JsonObject draft;
        try
        {
            draft = BuildEntry();
        }
        catch (Exception exception)
        {
            _status.Text = Error(exception);
            return;
        }

        _busy = true;
        _form.IsEnabled = false;
        _submitting = true;
        NavigationPage.SetHasBackButton(this, false);
        _status.Text = "Saving entry…";
        try
        {
            var saved = await _model.SaveAsync(draft);
            await CompleteAsync(saved);
        }
        catch (NutritionQueuedException exception)
        {
            _status.Text = exception.Message;
            if (_visible)
            {
                await Navigation.PopAsync();
            }
        }
        catch (Exception exception)
        {
            if (_visible)
            {
                _status.Text = $"{Error(exception)} Refresh and review before retrying.";
                if (exception is MomentumGroves.Mobile.Data.NutritionConflictException)
                {
                    await ReviewCoreAsync();
                }
            }
        }
        finally
        {
            _submitting = false;
            NavigationPage.SetHasBackButton(this, true);
            _busy = false;
            _form.IsEnabled = true;
            _save.IsEnabled = _model.Unconfirmed is null;
            _review.IsVisible = !_save.IsEnabled;
        }
    }

    /// <summary>
    /// Refreshes the current diary and prompts before rebasing a draft.
    /// </summary>
    /// <returns>The review task.</returns>
    private async Task ReviewAsync()
    {
        if (_busy)
        {
            return;
        }

        _busy = true;
        _form.IsEnabled = false;
        try
        {
            await ReviewCoreAsync();
        }
        finally
        {
            _busy = false;
            _form.IsEnabled = true;
            _save.IsEnabled = _model.Unconfirmed is null;
            _review.IsVisible = !_save.IsEnabled;
        }
    }

    /// <summary>
    /// Reconciles a lost response and asks before retrying or using a newer version.
    /// </summary>
    /// <returns>The review task.</returns>
    private async Task ReviewCoreAsync()
    {
        if (!_visible)
        {
            return;
        }

        using var request = new CancellationTokenSource();
        _read = request;
        try
        {
            var (day, entry) = await _model.ReviewAsync(request.Token);
            if (request.IsCancellationRequested || !_visible)
            {
                return;
            }

            _refreshed(day);
            if (entry is not null && JsonNode.DeepEquals(entry.Entry, _model.Unconfirmed))
            {
                await CompleteAsync(entry);
                return;
            }

            if (entry is null && _model.Version is null)
            {
                if (await DisplayAlert("Entry is absent", "The registration is absent from the refreshed diary. Register it again only if you still want it logged.",
                    "Allow retry", "Keep draft"))
                {
                    _model.RetryRegistration();
                    _status.Text = "Tap Save entry to retry with the same registration ID.";
                }
                return;
            }

            if (entry is null)
            {
                _status.Text = "This entry was deleted. Your draft is still here. Return to the diary to register a new entry.";
                return;
            }

            ShowPortion(entry.Entry);
            if (_model.Version is null)
            {
                _status.Text = "An entry with this registration ID already exists. Review it in the diary before making another registration.";
                return;
            }

            var prior = _model.Original;
            if (entry.Entry["type"]?.ToString() != prior["type"]?.ToString() || entry.Entry["unit"]?.ToString() != prior["unit"]?.ToString() ||
                (FirstIngredient(entry.Entry)?["servingBasis"] is JsonObject) != (FirstIngredient(prior)?["servingBasis"] is JsonObject))
            {
                _status.Text = "The entry's measurement changed. Your draft is still here. Reopen the entry from the diary to edit the new measurement.";
                return;
            }
            if (await DisplayAlert("Review saved entry",
                    $"{entry.Entry["name"]} · {entry.Entry["grams"]} {entry.Entry["unit"]}\n{_portion.Text}\nNotes: {entry.Entry["notes"]}\nUse this version with your draft?",
                    "Use version", "Keep draft"))
            {
                _useDraftBasis = _editableBasis && !_basis.Select(field => field.Text).SequenceEqual(_initialBasis);
                _model.ReapplyAgainst(entry);
                _status.Text = "Your inputs were kept. Review the portion preview, then save again.";
            }
        }
        catch (OperationCanceledException) when (request.IsCancellationRequested)
        {
            // The editor was closed.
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
            _read = null;
        }
    }

    /// <summary>
    /// Publishes an acknowledged entry and returns to the preceding page.
    /// </summary>
    /// <param name="entry">The confirmed saved entry.</param>
    /// <returns>The navigation task.</returns>
    private async Task CompleteAsync(DiaryEntry entry)
    {
        _confirmed(entry);
        if (_visible && Navigation.NavigationStack.LastOrDefault() == this)
        {
            await Navigation.PopAsync();
        }
    }
}
