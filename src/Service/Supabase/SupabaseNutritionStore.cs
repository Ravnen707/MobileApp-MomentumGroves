using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.DTO.Nutrition;

namespace MomentumGroves.Mobile.Service.Supabase;

internal sealed class SupabaseNutritionStore
{
    internal static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly SupabaseSessionService _session;

    /// <summary>
    /// Uses the app's existing authenticated Supabase session for nutrition operations.
    /// </summary>
    /// <param name="session">The shared session service.</param>
    public SupabaseNutritionStore(SupabaseSessionService session)
    {
        _session = session;
    }

    /// <summary>
    /// Reads the diary for one local calendar date.
    /// </summary>
    /// <param name="date">The selected date.</param>
    /// <param name="token">Cancels obsolete reads.</param>
    /// <returns>The ordered entries and day flags.</returns>
    public Task<DiaryDay> ReadDayAsync(DateOnly date, CancellationToken token)
    {
        return CallAsync<DiaryDay>("mobile_food_diary", new { selected_date = DateKey(date) }, "ok", token);
    }

    /// <summary>
    /// Reads the latest profile and the target effective on the selected date.
    /// </summary>
    /// <param name="date">The selected date.</param>
    /// <param name="token">Cancels obsolete reads.</param>
    /// <returns>The effective target and settings version.</returns>
    public Task<NutritionSettings> ReadSettingsAsync(DateOnly date, CancellationToken token)
    {
        return CallAsync<NutritionSettings>("mobile_nutrition_settings", new { selected_date = DateKey(date) }, "ok", token);
    }

    /// <summary>
    /// Saves the profile and a target effective from the selected date.
    /// </summary>
    /// <param name="date">The date that receives the new snapshot.</param>
    /// <param name="profile">The calculator profile.</param>
    /// <param name="version">The settings version observed when editing began.</param>
    /// <returns>The confirmed settings and authoritative targets.</returns>
    public Task<NutritionSettings> SaveSettingsAsync(DateOnly date, NutritionProfile profile, string version)
    {
        var payload = JsonSerializer.SerializeToElement(profile, Json);
        return CallAsync<NutritionSettings>("mobile_save_nutrition_settings",
            new { selected_date = DateKey(date), profile = ToRpcValue(payload), expected_version = version }, "saved", default);
    }

    /// <summary>
    /// Creates or replaces one diary entry.
    /// </summary>
    /// <param name="date">The entry's date.</param>
    /// <param name="entry">The complete diary entry, including optional web fields.</param>
    /// <param name="version">The original version, or null for a new entry.</param>
    /// <returns>The confirmed entry and its new version.</returns>
    public async Task<DiaryEntry> SaveEntryAsync(DateOnly date, JsonObject entry, string? version)
    {
        var result = await CallAsync<DiaryMutation>("mobile_save_food_diary_entry",
            new { selected_date = DateKey(date), entry = ToRpcValue(JsonSerializer.SerializeToElement(entry)), expected_version = version },
            "saved", default).ConfigureAwait(false);
        return new(result.Entry ?? throw new DataStoreException("Supabase did not return the saved entry."),
            result.Version ?? throw new DataStoreException("Supabase did not return the entry version."));
    }

    /// <summary>
    /// Deletes one diary entry using its observed version.
    /// </summary>
    /// <param name="date">The entry's date.</param>
    /// <param name="entry">The entry selected for deletion.</param>
    /// <returns>A task that completes after confirmation.</returns>
    public async Task DeleteEntryAsync(DateOnly date, DiaryEntry entry)
    {
        await CallAsync<JsonObject>("mobile_delete_food_diary_entry",
            new { selected_date = DateKey(date), entry_id = entry.Entry["id"]?.ToString(), expected_version = entry.Version },
            "deleted", default).ConfigureAwait(false);
    }

    /// <summary>
    /// Reads one food library page using the existing cursor contract.
    /// </summary>
    /// <param name="cursor">The last food ID, if any.</param>
    /// <param name="token">Cancels obsolete reads.</param>
    /// <returns>The food page in cursor order.</returns>
    public async Task<List<NutritionFood>> ReadFoodsAsync(long? cursor, CancellationToken token)
    {
        var json = await _session.RpcJsonAsync("mobile_foods", new { after_id = cursor }, token).ConfigureAwait(false);
        return Deserialize<List<NutritionFood>>(json);
    }

    /// <summary>
    /// Reads a recipe page or an exact recipe with ingredients.
    /// </summary>
    /// <param name="id">An exact recipe ID, when requested.</param>
    /// <param name="cursor">The previous page's cursor.</param>
    /// <param name="token">Cancels obsolete reads.</param>
    /// <returns>The recipe page and next cursor.</returns>
    public Task<LibraryPage<NutritionRecipe>> ReadRecipesAsync(long? id, long? cursor, CancellationToken token)
    {
        return CallAsync<LibraryPage<NutritionRecipe>>("mobile_recipes",
            new { recipe_id = id, after_id = cursor ?? 0, page_size = 25 }, "ok", token);
    }

    /// <summary>
    /// Reads a serving page or an exact serving with nutrition.
    /// </summary>
    /// <param name="id">An exact serving ID, when requested.</param>
    /// <param name="cursor">The previous page's cursor.</param>
    /// <param name="token">Cancels obsolete reads.</param>
    /// <returns>The serving page and next cursor.</returns>
    public Task<LibraryPage<NutritionServing>> ReadServingsAsync(long? id, long? cursor, CancellationToken token)
    {
        return CallAsync<LibraryPage<NutritionServing>>("mobile_servings",
            new { serving_id = id, after_id = cursor ?? 0, page_size = 25 }, "ok", token);
    }

    /// <summary>
    /// Formats a calendar date without a time or offset.
    /// </summary>
    /// <param name="date">The selected date.</param>
    /// <returns>The database date key.</returns>
    internal static string DateKey(DateOnly date)
    {
        return date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
    }

    /// <summary>
    /// Checks the application status independently from the HTTP status.
    /// </summary>
    /// <typeparam name="T">The successful response shape.</typeparam>
    /// <param name="name">The exposed RPC name.</param>
    /// <param name="arguments">The named RPC arguments.</param>
    /// <param name="expected">The required success status.</param>
    /// <param name="token">Cancels obsolete reads.</param>
    /// <returns>The validated response.</returns>
    private async Task<T> CallAsync<T>(string name, object arguments, string expected, CancellationToken token) where T : class
    {
        var json = await _session.RpcJsonAsync(name, arguments, token).ConfigureAwait(false);
        using var document = JsonDocument.Parse(json);
        var status = document.RootElement.GetProperty("status").GetString();
        if (status == "conflict")
        {
            throw new NutritionConflictException();
        }
        if (status != expected)
        {
            throw new DataStoreException(status == "invalid" ? "Supabase rejected these values. Review the form." :
                "Supabase returned an unexpected nutrition response.");
        }
        return Deserialize<T>(json);
    }

    /// <summary>
    /// Decodes a JSON response using the web contract's property names.
    /// </summary>
    /// <typeparam name="T">The response shape.</typeparam>
    /// <param name="json">The returned JSON.</param>
    /// <returns>The decoded document.</returns>
    private static T Deserialize<T>(string json) where T : class
    {
        return JsonSerializer.Deserialize<T>(json, Json) ?? throw new DataStoreException("Supabase returned no nutrition data.");
    }

    /// <summary>
    /// Converts JSON to plain CLR values understood by the Supabase SDK serializer.
    /// </summary>
    /// <param name="value">The value whose JSON types must be preserved.</param>
    /// <returns>A serializer-independent RPC value.</returns>
    private static object? ToRpcValue(JsonElement value)
    {
        return value.ValueKind switch
        {
            JsonValueKind.Object => value.EnumerateObject().ToDictionary(item => item.Name, item => ToRpcValue(item.Value)),
            JsonValueKind.Array => value.EnumerateArray().Select(ToRpcValue).ToArray(),
            JsonValueKind.Number when value.TryGetInt64(out var integer) => integer,
            JsonValueKind.Number when value.TryGetDecimal(out var number) => number,
            JsonValueKind.Number => value.GetDouble(),
            JsonValueKind.String => value.GetString(),
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => null
        };
    }
}
