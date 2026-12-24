using System;

namespace DoubleHop.Core2.Deployment.Options;

/// <summary>
/// Что нужно контейнеру AmneziaWG: образ, монтирование каталога конфига, команда и TUN.
/// </summary>
/// <remarks>
/// <para>
/// Набор одинаков у туннеля и у AWG-сервиса: контейнер у них одной формы, различаются только
/// содержимое конфига и имя интерфейса. Пока эти поля были продублированы в двух наборах
/// настроек, правка одного забывалась в другом.
/// </para>
/// <para>
/// Туннель расширяет набор (<see cref="TunnelStepOptions"/>) проверкой handshake и именем
/// проекта compose; сервису дополнительных параметров не нужно, поэтому он пользуется
/// этим типом напрямую.
/// </para>
/// </remarks>
public record AwgContainerStepOptions
{
    /// <summary>
    /// Корень каталогов интерфейсов: у каждого интерфейса свой подкаталог
    /// (<c>/opt/doublehop/awg/awg0/awg0.conf</c>), поэтому туннель и сервисы
    /// на AmneziaWG не мешают друг другу.
    /// </summary>
    public string DirectoryRoot { get; init; } = Consts.Paths.Awg;

    /// <summary>
    /// Образ AmneziaWG: апстримный, из Docker Hub. В нём есть и <c>awg-quick</c>, и
    /// <c>amneziawg-go</c>, поэтому собственная сборка не нужна.
    /// </summary>
    public string Image { get; init; } = Consts.Images.AmneziaAwgGo;

    /// <summary>
    /// Куда образ ждёт конфиг внутри контейнера: родной каталог amneziawg-go. Каталог
    /// интерфейса с узла монтируется сюда, поэтому файл <c>awg0.conf</c> оказывается там,
    /// где его ищет и демон, и <c>awg-quick</c>.
    /// </summary>
    public string ContainerConfigDirectory { get; init; } = Consts.Containers.AwgConfig;

    /// <summary>
    /// Команда контейнера. Подставляет <c>{interface}</c> и <c>{config}</c> — путь к файлу
    /// конфига внутри контейнера.
    /// </summary>
    /// <remarks>
    /// <para>
    /// По умолчанию интерфейс поднимает <c>awg-quick</c>: он читает <c>.conf</c> и применяет
    /// ключи, пиры и адреса. <c>amneziawg-go awg0</c> (как и wireguard-go, от которого он
    /// происходит) конфиг сам не читает — создаёт устройство и ждёт настройки через UAPI,
    /// поэтому с одной этой командой интерфейс поднялся бы пустым и handshake не случился бы
    /// никогда.
    /// </para>
    /// <para>
    /// <c>exec tail -f /dev/null</c> держит контейнер живым: <c>awg-quick up</c> завершается
    /// сразу после настройки, а вместе с контейнером ушёл бы и его сетевой namespace.
    /// В compose команда передаётся как <c>["/bin/sh", "-c", …]</c>, поэтому здесь она
    /// записана целиком, без кавычек вокруг <c>sh -c</c>.
    /// </para>
    /// </remarks>
    public string Command { get; init; } = Consts.Containers.AwgUpCommand;

    /// <summary>
    /// Устройство TUN, которое пробрасывается в контейнер. Нужно userspace-реализации
    /// (<c>amneziawg-go</c> создаёт в нём интерфейс); при работе через модуль ядра
    /// не используется. null — не пробрасывать.
    /// </summary>
    public string? TunDevice { get; init; } = "/dev/net/tun";

    /// <summary>Сколько ждать docker-команд и записи файлов.</summary>
    public TimeSpan CommandTimeout { get; init; } = TimeSpan.FromMinutes(2);
}
