using System.Globalization;
using DoubleHop.Core.Localization;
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

		// Языки лежат в пакете приложения как MauiAsset. Чтение асинхронное, но оно должно
		// закончиться до создания первого окна — иначе разметка покажет ключи вместо подписей.
		var diagnostics = LanguageAssets.LoadAsync(preferredCode: null).GetAwaiter().GetResult();

		ApplyUiCulture();

		// Проект живёт в одном месте: оба экрана (список узлов и узел) спрашивают его отсюда.
		builder.Services.AddSingleton(new WorkspaceStore(FileSystem.Current.AppDataDirectory));
		builder.Services.AddSingleton<ProjectSession>();
		builder.Services.AddSingleton<ProjectImporter>();

		builder.Services.AddSingleton<NodeMonitor>();
		builder.Services.AddSingleton<NodesViewModel>();
		builder.Services.AddSingleton<NodesPage>();

		// Экран узла создаётся на каждый переход: у него свой узел и своё состояние опроса.
		builder.Services.AddTransient<NodeViewModel>();
		builder.Services.AddTransient<NodePage>();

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
