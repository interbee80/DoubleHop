using System.Globalization;
using DoubleHop.Core.Deployment.Options;
using DoubleHop.Core.Deployment.Ssh;
using DoubleHop.Core.Localization;
using DoubleHop.Core.Monitoring;
using DoubleHop.Core.Security;
using DoubleHop.Core.Storage;
using DoubleHop.Mobile.Pages;
using DoubleHop.Mobile.Services;
using DoubleHop.Mobile.ViewModels;
using Microsoft.Extensions.Logging;

namespace DoubleHop.Mobile;

public static class MauiProgram
{
	public static MauiApp CreateMauiApp()
	{
		var builder = MauiApp.CreateBuilder();

		builder
			.UseMauiApp<App>()
			.ConfigureFonts(fonts =>
			{
				fonts.AddFont("OpenSans-Regular.ttf", "OpenSansRegular");
				fonts.AddFont("OpenSans-Semibold.ttf", "OpenSansSemibold");
			});

		// Секреты SSH хранит Keystore: подменяем провайдера ядра до того, как проект будет прочитан.
		SecretBox.Use(new VaultSecretBox(new SecureStorageVault(), SecureStorageVault.Scheme));

		// Состояние рабочего каталога читается до первого обращения к нему: иначе «последний
		// проект» и выбранный язык остаются пустыми, и после перезапуска приложение снова
		// показывает «проекта ещё нет», хотя файл лежит в рабочем каталоге.
		var store = new WorkspaceStore(FileSystem.Current.AppDataDirectory);
		store.Load();

		// Языки лежат в пакете приложения как MauiAsset. Загрузка должна закончиться до
		// создания первого окна — иначе разметка покажет ключи вместо подписей; поэтому
		// ждём её здесь, но на пуле потоков, а не на потоке интерфейса: приложение ещё
		// не создано, и занимать главный поток незачем.
		var diagnostics = Task.Run(() => LanguageAssets.LoadAsync(store.Settings.Language))
			.GetAwaiter().GetResult();

		ApplyUiCulture();

		// Состояние приложения: опрос замирает, когда оно свёрнуто. Подписку на события
		// окна делает App — окно создаётся там, а не в контейнере.
		builder.Services.AddSingleton<AppLifecycle>();

		// Проект живёт в одном месте: оба экрана (список узлов и узел) спрашивают его отсюда.
		builder.Services.AddSingleton(store);
		builder.Services.AddSingleton<ProjectSession>();
		builder.Services.AddSingleton<ProjectImporter>();

		// Опрос — один на приложение: у него своя база прошлых замеров, из которой считается
		// загрузка процессора. Второй экземпляр означал бы две независимые базы на один узел.
		builder.Services.AddSingleton<NodeMonitor>();
		builder.Services.AddSingleton<NodeProbe>();

		builder.Services.AddSingleton<NodesViewModel>();
		builder.Services.AddSingleton<NodesPage>();

		// Экран узла создаётся на каждый переход: у него свой узел и своё состояние опроса.
		builder.Services.AddTransient<NodeViewModel>();
		builder.Services.AddTransient<NodePage>();

		// Карточка сервиса: свой сервис на переход, проект общий.
		builder.Services.AddTransient<ServiceViewModel>();
		builder.Services.AddTransient<ServicePage>();

		// Как создать экран узла, знает контейнер: список не лезет за ним через Handler.MauiContext.
		builder.Services.AddSingleton<NodePageFactory>(provider =>
			() => provider.GetRequiredService<NodePage>());

		// То же для карточки сервиса: её открывает экран узла.
		builder.Services.AddSingleton<ServicePageFactory>(provider =>
			() => provider.GetRequiredService<ServicePage>());

#if DEBUG
		builder.Logging.AddDebug();
#endif

		var app = builder.Build();

		foreach (var diagnostic in diagnostics)
			app.Services.GetService<ILoggerFactory>()?.CreateLogger("localization").LogWarning("{Diagnostic}", diagnostic);

		return app;
	}

	/// <summary>
	/// Культура интерфейса под выбранный язык.
	/// </summary>
	/// <remarks>
	/// Меняется только <see cref="CultureInfo.CurrentUICulture"/>: <c>CurrentCulture</c> отвечает
	/// за разбор чисел (разделитель дробной части) и остаётся системной — так же сделано
	/// в настольном приложении.
	/// </remarks>
	private static void ApplyUiCulture()
	{
		try
		{
			var culture = CultureInfo.GetCultureInfo(Localizer.Current.Code);

			CultureInfo.DefaultThreadCurrentUICulture = culture;
			CultureInfo.CurrentUICulture = culture;
		}
		catch (CultureNotFoundException)
		{
			// Языка нет в системе (например, свой «xx.json») — строки всё равно из файла.
		}
	}
}
