using MomentumGroves.Mobile.Service.Supabase;
using static MomentumGroves.Mobile.DTO.TrainingData;

namespace MomentumGroves.Mobile.Data.Supabase;

internal sealed class SupabaseTrainingStore(SupabaseSessionService session, SupabaseTrainingImageCache? images = null) : ITrainingStore
{
    private sealed record WeightOutcome(string Status, decimal? Kg);

    public async Task<TrainingState> ReadAsync(CancellationToken token = default) =>
        new(await session.RpcAsync<Programmes>("mobile_training", new { }, token).ConfigureAwait(false), []);

    public Task<string?> GetImageAsync(string reference, CancellationToken token) =>
        images?.GetAsync(reference, token) ?? Task.FromResult<string?>(null);

    public async Task<WeightSave> SaveWeightAsync(string exerciseId, decimal kg, decimal baseline)
    {
        var outcome = await session.RpcAsync<WeightOutcome>("mobile_save_weight",
            new { exercise_id = exerciseId, expected_kg = baseline, requested_kg = kg });
        if (outcome.Status != "saved")
            throw new DataStoreException(outcome.Status switch
            {
                "conflict" => $"The current shared weight is {outcome.Kg} kg. Refresh and review before saving again.",
                "missing" => "This exercise is unavailable. Refresh the programme.",
                _ => "Enter a valid weight and try again."
            });
        return new(outcome.Kg ?? throw new DataStoreException("Supabase did not return the saved weight."));
    }

    public Task<IReadOnlyList<WeightEdit>> DiscardConflictsAsync() => Task.FromResult<IReadOnlyList<WeightEdit>>([]);
}
