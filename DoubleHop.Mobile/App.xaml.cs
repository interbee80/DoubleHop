using DoubleHop.Mobile.Pages;

namespace DoubleHop.Mobile;

public partial class App : Application
{
	private readonly IServiceProvider _services;

	public App(IServiceProvider services)
	{
		InitializeComponent();

		_services = services;
	}

	protected override Window CreateWindow(IActivationState? activationState)
	{
		// Корень навигации — список узлов; экран узла открывается из него по выбранной строке.
		var page = _services.GetRequiredService<NodesPage>();

		return new Window(new NavigationPage(page));
	}
}
