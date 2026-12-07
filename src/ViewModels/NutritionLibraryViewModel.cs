using MomentumGroves.Mobile.DTO.Nutrition;
using MomentumGroves.Mobile.Service.Supabase;

namespace MomentumGroves.Mobile.ViewModels;

internal sealed class NutritionLibraryViewModel
{
    private readonly SupabaseNutritionStore _store;
    public NutritionLibraryKind Kind { get; }
    public List<NutritionChoice> Items { get; } = [];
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
    /// Appends a confirmed page and advances the cursor.
    /// </summary>
    /// <param name="items">The confirmed items.</param>
    /// <param name="cursor">The next cursor, if any.</param>
    public void Apply(NutritionChoice[] items, long? cursor)
    {
        Items.AddRange(items);
        NextCursor = cursor;
        Loaded = true;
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
