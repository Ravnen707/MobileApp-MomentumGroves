using System.Globalization;
using MomentumGroves.Mobile.Data;
using MomentumGroves.Mobile.DTO.Nutrition;

namespace MomentumGroves.Mobile.Views.Nutrition;

internal static class NutritionControls
{
    /// <summary>
    /// Builds an action consistent with the app's dark palette.
    /// </summary>
    /// <param name="title">The action label.</param>
    /// <param name="action">The action to invoke.</param>
    /// <param name="primary">Whether to use the primary accent.</param>
    /// <returns>The configured button.</returns>
    public static Button Action(string title, Func<Task> action, bool primary = false)
    {
        var button = new Button { Text = title, BackgroundColor = Color.FromArgb(primary ? "#a6da7e" : "#34413b"),
            TextColor = primary ? Color.FromArgb("#101417") : Colors.White };
        button.Clicked += async (_, _) => await action();
        return button;
    }

    /// <summary>
    /// Builds a readable nutrition label.
    /// </summary>
    /// <param name="text">The displayed content.</param>
    /// <param name="muted">Whether to use secondary text color.</param>
    /// <returns>The configured label.</returns>
    public static Label Text(string text = "", bool muted = false)
    {
        return new() { Text = text, TextColor = Color.FromArgb(muted ? "#9ba9ac" : "#eef2f1") };
    }

    /// <summary>
    /// Builds a field associated with its visible and accessibility label.
    /// </summary>
    /// <param name="label">The field name.</param>
    /// <param name="keyboard">An optional keyboard type.</param>
    /// <returns>The configured entry.</returns>
    public static Entry Field(string label, Keyboard? keyboard = null)
    {
        var entry = new Entry { Placeholder = label, TextColor = Colors.White, Keyboard = keyboard ?? Keyboard.Default };
        SemanticProperties.SetDescription(entry, label);
        return entry;
    }

    /// <summary>
    /// Parses a finite form number using local or invariant decimal separators.
    /// </summary>
    /// <param name="entry">The numeric field.</param>
    /// <param name="optional">Whether an empty field represents an unknown value.</param>
    /// <returns>The entered value or null for an optional empty field.</returns>
    public static double? ReadNumber(Entry entry, bool optional = false)
    {
        if (optional && string.IsNullOrWhiteSpace(entry.Text))
        {
            return null;
        }

        if ((double.TryParse(entry.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out var value) ||
             double.TryParse(entry.Text?.Replace(',', '.'), NumberStyles.Float, CultureInfo.InvariantCulture, out value)) &&
            double.IsFinite(value))
        {
            return value;
        }

        throw new DataStoreException($"Enter a valid number for {entry.Placeholder}.");
    }

    /// <summary>
    /// Formats a confirmed metric and its remaining amount and range.
    /// </summary>
    /// <param name="band">The metric to display.</param>
    /// <param name="preview">Whether this is a target preview without consumed amounts.</param>
    /// <param name="showProgress">Whether remaining amounts and progress are assessed.</param>
    /// <returns>The metric label.</returns>
    public static string Metric(NutrientBand band, bool preview = false, bool showProgress = true)
    {
        var unit = band.Name == "Calories" ? "kcal" : "g";
        var line = preview ? $"{band.Name} {band.Target:0.#} {unit}" : $"{band.Name} {band.Actual?.ToString("0.#") ?? "unknown"} {unit}";
        if (!preview && band.Target is double target)
        {
            line += $" / {target:0.#} {unit}";
            if (showProgress && band.Actual is double actual)
            {
                var progress = target > 0 ? Math.Clamp(100 * actual / target, 0, 100) : 0;
                line += $" · {Math.Max(0, target - actual):0.#} remaining · {progress:0}%";
            }
        }

        if (band.Low is double low)
        {
            line += band.Good is double good ? $"\nRange {low:0.#}–{good:0.#} {unit} · high through {band.High:0.#}" : $"\nAt least {low:0.#} {unit}";
        }

        return band.Assessment is null ? line : $"{line} · {band.Assessment}";
    }

    /// <summary>
    /// Keeps transport and unexpected errors free of server details.
    /// </summary>
    /// <param name="error">The operation error.</param>
    /// <returns>A message suitable for an inline status label.</returns>
    public static string Error(Exception error)
    {
        return error is DataStoreException or NutritionConflictException or NutritionConnectionException ? error.Message : "Could not complete the request. Check the connection and try again.";
    }
}
