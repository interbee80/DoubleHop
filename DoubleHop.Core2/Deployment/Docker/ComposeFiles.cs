using System.Text;
using DoubleHop.Core2.Deployment.Format;
using DoubleHop.Core2.Deployment.Options;
using DoubleHop.Core2.Ssh;

namespace DoubleHop.Core2.Deployment.Docker;

/// <summary>
/// Файл compose и команды для него — единственное место, где пишется YAML контейнера.
/// </summary>
/// <remarks>
/// <para>
/// Compose сам пересоздаёт контейнер, когда меняется описание, поэтому отдельных меток
/// с отпечатком не нужно: файл на узле и есть описание. Каталог контейнера = проект
/// compose: у каждого интерфейса и сервиса свой файл, поэтому <c>up -d</c> одного
/// не задевает соседей.
/// </para>
/// <para>
/// Все значения пишутся в кавычках (<see cref="YamlText"/>): пути с двоеточиями и порты
/// в виде «8080:80/tcp» без кавычек YAML разбирает по-своему.
/// </para>
/// <para>
/// Файл собирается с <c>LF</c>: шаблон пишется <c>AppendLine</c>, а приложение работает
/// на Windows — на узле <c>CRLF</c> в compose читается, но хеш описания и содержимое
/// расходились бы при переносе проекта между машинами.
/// </para>
/// </remarks>
internal static class ComposeFiles
{
    /// <summary>Имя файла compose в каталоге сервиса или интерфейса.</summary>
    public const string DefaultFileName = Consts.Files.ComposeFileName;

    /// <summary>Описание контейнера в YAML.</summary>
    public static string Spec(ComposeContainer container)
    {
        var builder = new StringBuilder();

        builder.AppendLine(container.Comment.Length > 0
            ? container.Comment
            : $"# Сгенерировано DoubleHop: {container.ContainerName}.");
        builder.AppendLine("# Файл перезаписывается прогоном пайпа: правки делайте в модели проекта.");
        builder.AppendLine("services:");
        builder.AppendLine($"  {container.ServiceName}:");
        builder.AppendLine($"    image: {YamlText.Quote(container.Image)}");
        builder.AppendLine($"    container_name: {YamlText.Quote(container.ContainerName)}");
        builder.AppendLine($"    restart: {container.Restart}");

        if (container.NetworkMode is { Length: > 0 } networkMode)
            builder.AppendLine($"    network_mode: {networkMode}");

        if (container.CapAdd.Count > 0)
        {
            builder.AppendLine("    cap_add:");

            foreach (var capability in container.CapAdd)
                builder.AppendLine($"      - {YamlText.Quote(capability)}");
        }

        if (container.Ports.Count > 0)
        {
            builder.AppendLine("    ports:");

            foreach (var port in container.Ports)
                builder.AppendLine($"      - {YamlText.Quote(port)}");
        }

        // Точку входа задаём сами: в образе может быть что угодно, а запускать нужно наш скрипт.
        if (container.Entrypoint.Count > 0)
        {
            builder.AppendLine("    entrypoint:");

            foreach (var argument in container.Entrypoint)
                builder.AppendLine($"      - {YamlText.Quote(argument)}");
        }

        if (container.TunDevice is { Length: > 0 } device)
        {
            builder.AppendLine("    devices:");
            builder.AppendLine($"      - {YamlText.Quote($"{device}:{device}")}");
        }

        if (container.Volumes.Count > 0)
        {
            builder.AppendLine("    volumes:");

            foreach (var volume in container.Volumes)
                builder.AppendLine($"      - {YamlText.Quote(volume)}");
        }

        if (container.Environment.Count > 0)
        {
            builder.AppendLine("    environment:");

            foreach (var (key, value) in container.Environment)
                builder.AppendLine($"      {key}: {YamlText.Quote(value)}");
        }

        // Журнал: параметры драйвера пишутся отдельным блоком, иначе YAML прочитал бы их
        // как поля сервиса. Пустой набор параметров тоже допустим — например у driver: none.
        if (container.Logging is { } logging)
        {
            builder.AppendLine("    logging:");
            builder.AppendLine($"      driver: {YamlText.Quote(logging.Driver)}");

            if (logging.Options.Count > 0)
            {
                builder.AppendLine("      options:");

                foreach (var (key, value) in logging.Options)
                    builder.AppendLine($"        {key}: {YamlText.Quote(value)}");
            }
        }

        if (container.Command is { Length: > 0 } command)
        {
            builder.AppendLine("    command:");
            builder.AppendLine($"      - {YamlText.Quote("/bin/sh")}");
            builder.AppendLine($"      - {YamlText.Quote("-c")}");
            builder.AppendLine($"      - {YamlText.Quote(command)}");
        }

        return LineEndings.Lf(builder.ToString());
    }

    /// <summary>Путь к файлу compose в каталоге сервиса или интерфейса.</summary>
    public static string SpecPath(string directory, string fileName = DefaultFileName) =>
        $"{directory.TrimEnd('/')}/{fileName}";

    /// <summary>Запуск и пересоздание: compose сам решает, что изменилось.</summary>
    public static string Up(string specPath) =>
        $"docker compose -f {RemotePath.Quote(specPath)} up -d --remove-orphans";

    /// <summary>Перезапуск без пересоздания: поменялся только конфиг.</summary>
    public static string Restart(string specPath) =>
        $"docker compose -f {RemotePath.Quote(specPath)} restart";
}
