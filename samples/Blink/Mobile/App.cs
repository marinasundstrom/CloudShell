using Blink.Client;
using Microsoft.AspNetCore.Components.WebView.Maui;
namespace Blink.Mobile;

public class App : Application
{
    protected override Window CreateWindow(IActivationState? activationState)
    {
        var view = new BlazorWebView { HostPage = "wwwroot/index.html" };
        view.RootComponents.Add(new RootComponent { Selector = "#app", ComponentType = typeof(BlinkPanel) });
        return new Window(new ContentPage { Content = view });
    }
}
