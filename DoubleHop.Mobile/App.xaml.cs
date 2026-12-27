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
		// Экран узлов — корень навигации: позже сюда добавятся карточка узла и шаринг.
		var page = _services.GetRequiredService<NodesPage>();

		return new Window(new NavigationPage(page));
	}
}
