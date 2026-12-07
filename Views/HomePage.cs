using MomentumGroves.Mobile.Configuration;
using MomentumGroves.Mobile.Views.Nutrition;

namespace MomentumGroves.Mobile.Views;

public sealed class HomePage : ContentPage
{
    /// <summary>
    /// Builds the home menu and resolves destinations only when selected.
    /// </summary>
    /// <param name="services">The destination services.</param>
    /// <param name="provider">The active data provider.</param>
    public HomePage(IServiceProvider services, DataProvider provider)
    {
        Title = "Momentum Groves";
        BackgroundColor = Color.FromArgb("#101417");
        var content = new VerticalStackLayout
        {
            Padding = 24,
            Spacing = 14,
            Children =
            {
                new Image
                {
                    Source = "momentum_groves_logo.png",
                    Aspect = Aspect.AspectFit,
                    HeightRequest = 200,
                    HorizontalOptions = LayoutOptions.Fill
                }
            }
        };
        var buttons = new List<Button>();

        List<(string Label, Func<Page> Resolve)> pages =
        [
            ("Training", services.GetRequiredService<OfflineTrainingPage>),
            ("Food", services.GetRequiredService<MainPage>),
            ("Settings", services.GetRequiredService<SettingsMenuPage>)
        ];
        if (provider.IsCloud)
        {
            pages.Insert(2, ("Nutrition", services.GetRequiredService<NutritionPage>));
        }
        foreach (var (label, resolve) in pages)
        {
            var primary = label == "Nutrition";
            var button = new Button { Text = label, BackgroundColor = Color.FromArgb(primary ? "#a6da7e" : "#27312b"), TextColor = primary ? Color.FromArgb("#101417") : Colors.White };
            buttons.Add(button);
            button.Clicked += async (_, _) =>
            {
                SetEnabled(buttons, false);
                try
                {
                    if (Navigation.NavigationStack.LastOrDefault() == this)
                    {
                        await Navigation.PushAsync(resolve());
                    }
                }
                finally
                {
                    SetEnabled(buttons, true);
                }
            };
            content.Children.Add(button);
        }

        Content = content;
    }

    /// <summary>
    /// Enables or disables the destination buttons during navigation.
    /// </summary>
    /// <param name="buttons">The home buttons.</param>
    /// <param name="enabled">Whether taps are accepted.</param>
    private static void SetEnabled(IEnumerable<Button> buttons, bool enabled)
    {
        foreach (var button in buttons)
        {
            button.IsEnabled = enabled;
        }
    }
}
