using System.Text.Json;
using MomentumGroves.Mobile.DTO.Nutrition;
using MomentumGroves.Mobile.Service.Supabase;

namespace MomentumGroves.Mobile.ViewModels;

internal sealed class NutritionLibraryViewModel
{
    private readonly SupabaseNutritionStore _store;
    public NutritionLibraryKind Kind { get; }
    public string Query { get; private set; } = "";
    public long? NextCursor { get; private set; }
    public bool Loaded { get; private set; }

    /// <summary>
    /// Holds cursor state for one paginated library browser.
    /// </summary>
    /// <param name="store">The nutrition store.</param>
    /// <param name="kind">The library to browse.</param>
    public NutritionLibraryViewModel(SupabaseNutritionStore store, NutritionLibraryKind kind)
    {
        _store = store;
        Kind = kind;
    }

    /// <summary>
    /// Fetches exactly one cursor page without changing state until it succeeds.
    /// </summary>
    /// <param name="token">Cancels an obsolete browse request.</param>
    /// <returns>The page rows and next cursor.</returns>
    public async Task<(NutritionChoice[] Items, long? Cursor)> ReadAsync(CancellationToken token)
    {
        if (Query.Length > 0)
        {
            var results = await _store.SearchAsync(Kind, Query, NextCursor, token).ConfigureAwait(false);
            return (results.Items.Select(SearchChoice).ToArray(), results.NextAfterId);
        }

        switch (Kind)
        {
            case NutritionLibraryKind.Recipes:
                var recipes = await _store.ReadRecipesAsync(null, NextCursor, token).ConfigureAwait(false);
                return (recipes.Items.Select(item => new NutritionChoice(item.Id, item.Name,
                    $"{item.Kcal:0.#} kcal total" + (item.MealWeightInGrams is double grams ? $" · {grams:0.#} g" : ""), item)).ToArray(), recipes.NextAfterId);
            case NutritionLibraryKind.Servings:
                var servings = await _store.ReadServingsAsync(null, NextCursor, token).ConfigureAwait(false);
                return (servings.Items.Select(item => new NutritionChoice(item.Id, item.Name,
                    $"{item.Weight:0.#} g · {item.SourceName ?? "Source unavailable"}", item)).ToArray(), servings.NextAfterId);
            default:
                var foods = await _store.ReadFoodsAsync(NextCursor, token).ConfigureAwait(false);
                return (foods.Select(item => new NutritionChoice(item.Id, item.Name, $"{item.Kcal:0.#} kcal per 100 {item.Unit}", item)).ToArray(),
                    foods.Count == 100 ? foods[^1].Id : null);
        }
    }

    /// <summary>
    /// Advances the cursor after a confirmed page.
    /// </summary>
    /// <param name="cursor">The next cursor, if any.</param>
    public void Apply(long? cursor)
    {
        NextCursor = cursor;
        Loaded = true;
    }

    /// <summary>
    /// Starts a new query without reusing the previous query's cursor.
    /// </summary>
    /// <param name="query">The new search term, or empty for browsing.</param>
    public void Reset(string query)
    {
        Query = query;
        NextCursor = null;
        Loaded = false;
    }

    /// <summary>
    /// Builds a display choice from a server-side search hit.
    /// </summary>
    /// <param name="hit">The matching library item.</param>
    /// <returns>The choice used by the virtualized collection.</returns>
    private NutritionChoice SearchChoice(NutritionSearchHit hit)
    {
        var json = SupabaseNutritionStore.Json;
        switch (Kind)
        {
            case NutritionLibraryKind.Recipes:
                var recipe = hit.Source.Deserialize<NutritionRecipe>(json)!;
                return new(hit.Id, hit.Name, recipe.FinishedWeight is > 0 ? $"{recipe.FinishedWeight:0.#} g" : "Recipe", recipe);
            case NutritionLibraryKind.Servings:
                var serving = hit.Source.Deserialize<NutritionServing>(json)!;
                return new(hit.Id, hit.Name, $"{serving.Weight:0.#} g", serving);
            default:
                var food = hit.Source.Deserialize<NutritionFood>(json)!;
                return new(hit.Id, hit.Name, $"{food.Kcal:0.#} kcal per 100 {food.Unit}", food);
        }
    }

    /// <summary>
    /// Loads the exact source when detail fields are required.
    /// </summary>
    /// <param name="choice">The selected row.</param>
    /// <param name="token">Cancels an obsolete detail request.</param>
    /// <returns>The exact recipe, serving or already loaded food.</returns>
    public async Task<object?> ReadDetailAsync(NutritionChoice choice, CancellationToken token)
    {
        switch (Kind)
        {
            case NutritionLibraryKind.Recipes:
                return (await _store.ReadRecipesAsync(choice.Id, null, token)).Items.SingleOrDefault();
            case NutritionLibraryKind.Servings:
                return (await _store.ReadServingsAsync(choice.Id, null, token)).Items.SingleOrDefault();
            default:
                return choice.Source;
        }
    }
}
