using System;
using System.Security.Cryptography;
using DoubleHop.Core.Models;
using DoubleHop.Core.Localization;

namespace DoubleHop.Core.Ssh;

/// <summary>
/// Проверка ключа хоста: сервер должен быть тем, к кому мы шли, а не подменой.
/// </summary>
/// <remarks>
/// <para>
/// Отпечаток считается по всему блобу ключа (base64 от SHA-256, как в OpenSSH:
/// «SHA256:…» без выравнивающих «=»). Считаем его сами, а не берём из библиотеки:
/// формат отпечатка тогда один и тот же для журнала, настроек узла и ручной сверки.
/// </para>
/// <para>
/// Режимы:
/// <see cref="TrustOnFirstUse"/> — принимаем любой ключ и запоминаем отпечаток (его нужно
/// показать пользователю, чтобы он закрепил его в настройках узла);
/// <see cref="Pinned"/> — принимаем только заранее известный отпечаток, иначе подключение
/// отклоняется с понятной ошибкой (администратор может сверить отпечаток с сервером
/// через консоль хостера).
/// </para>
/// </remarks>
public sealed record SshHostKeyPolicy(string? PinnedFingerprint, bool AllowUnknown)
{
    /// <summary>Принимаем ключ и запоминаем отпечаток: закрепление — за пользователем.</summary>
    public static SshHostKeyPolicy TrustOnFirstUse { get; } = new(null, AllowUnknown: true);

    /// <summary>Принимаем только этот отпечаток («SHA256:…»).</summary>
    public static SshHostKeyPolicy Pinned(string fingerprint) =>
        new(Normalize(fingerprint) ?? throw new ArgumentException(Localizer.T("Error.Ssh.EmptyFingerprint"), nameof(fingerprint)),
            AllowUnknown: false);

    /// <summary>
    /// Готовое правило из настроек узла: явное «не проверять» сильнее отпечатка,
    /// пустой отпечаток тоже означает первое подключение.
    /// </summary>
    public static SshHostKeyPolicy From(SshAccess access)
    {
        ArgumentNullException.ThrowIfNull(access);

        if (access.AllowUnknownHostKey)
            return TrustOnFirstUse;

        var pinned = Normalize(access.HostKeyFingerprint);
        return pinned is null ? TrustOnFirstUse : new SshHostKeyPolicy(pinned, AllowUnknown: false);
    }

    /// <summary>
    /// Принять ли этот ключ хоста. <paramref name="fingerprint"/> — его отпечаток
    /// в формате OpenSSH, его и стоит показывать в отчётах.
    /// </summary>
    public bool Accept(byte[] hostKey, out string fingerprint)
    {
        ArgumentNullException.ThrowIfNull(hostKey);

        fingerprint = Fingerprint(hostKey);

        if (AllowUnknown)
            return true;

        // Сравниваем в одном виде: закреплённый отпечаток мог прийти и как «SHA256:…»,
        // и как голая base64-строка из консоли.
        var pinned = Normalize(PinnedFingerprint);

        return pinned is not null &&
               string.Equals(pinned, Normalize(fingerprint), StringComparison.Ordinal);
    }

    /// <summary>Отпечаток блоба ключа в формате OpenSSH: «SHA256:…» без «=» на конце.</summary>
    public static string Fingerprint(byte[] hostKey)
    {
        ArgumentNullException.ThrowIfNull(hostKey);

        var hash = SHA256.HashData(hostKey);
        return "SHA256:" + Convert.ToBase64String(hash).TrimEnd('=');
    }

    /// <summary>
    /// Приводит отпечаток к сравнимому виду: убирает лишние пробелы и выравнивающие «=»,
    /// чтобы скопированный из консоли отпечаток совпадал с нашим.
    /// </summary>
    private static string? Normalize(string? fingerprint)
    {
        if (string.IsNullOrWhiteSpace(fingerprint))
            return null;

        var normalized = fingerprint.Trim().Replace(" ", "", StringComparison.Ordinal);

        if (normalized.StartsWith("SHA256:", StringComparison.OrdinalIgnoreCase))
            normalized = normalized["SHA256:".Length..];

        return normalized.TrimEnd('=');
    }
}
