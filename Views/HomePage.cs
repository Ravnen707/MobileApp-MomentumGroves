using MomentumGroves.Mobile.Configuration;

namespace MomentumGroves.Mobile.Views;

public sealed class HomePage : ContentPage
{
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
        void EnableButtons(bool enabled)
        {
            foreach (var button in buttons)
                button.IsEnabled = enabled;
        }

        (string Label, Func<Page> Resolve)[] pages =
        [
            ("Training", services.GetRequiredService<OfflineTrainingPage>),
            ("Food", services.GetRequiredService<MainPage>),
            (provider.IsCloud ? "PC settings" : "Sync to PC", services.GetRequiredService<PcSyncPage>),
            ("Settings", services.GetRequiredService<DataSettingsPage>)
        ];
        foreach (var (label, resolve) in pages)
        {
            var sync = label is "PC settings" or "Sync to PC";
            var button = new Button { Text = label, BackgroundColor = Color.FromArgb(sync ? "#a6da7e" : "#27312b"), TextColor = sync ? Color.FromArgb("#101417") : Colors.White };
            buttons.Add(button);
            button.Clicked += async (_, _) =>
            {
                EnableButtons(false);
                try
                {
                    if (Navigation.NavigationStack.LastOrDefault() == this)
                        await Navigation.PushAsync(resolve());
                }
                finally
                {
                    EnableButtons(true);
                }
            };
            content.Children.Add(button);
        }

        Content = content;
    }
}
