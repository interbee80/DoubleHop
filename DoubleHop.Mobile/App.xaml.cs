using DoubleHop.Mobile.Pages;
using DoubleHop.Mobile.Services;

namespace DoubleHop.Mobile;

public partial class App : Application
{
	private readonly IServiceProvider _services;
	private readonly AppLifecycle _lifecycle;

	public App(IServiceProvider services, AppLifecycle lifecycle)
	{
		InitializeComponent();

		_services = services;
		_lifecycle = lifecycle;
	}

	protected override Window CreateWindow(IActivationState? activationState)
	{
		// Корень навигации — список узлов; экран узла открывается из него по выбранной строке.
		var page = _services.GetRequiredService<NodesPage>();

		var window = new Window(new NavigationPage(page));

		// Сворачивание и возврат: опрос должен замирать вместе с приложением, а не
		// тратить батарею до тех пор, пока Android не заморозит процесс.
		window.Deactivated += (_, _) => _lifecycle.SetForeground(false);
		window.Stopped += (_, _) => _lifecycle.SetForeground(false);
		window.Activated += (_, _) => _lifecycle.SetForeground(true);
		window.Resumed += (_, _) => _lifecycle.SetForeground(true);

		return window;
	}
}
