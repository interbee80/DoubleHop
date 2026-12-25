using System;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using DoubleHop.Core.Localization;

namespace DoubleHop.Core.Security;

/// <summary>
/// Провайдер по умолчанию: DPAPI на Windows, открытый base64 там, где DPAPI нет.
/// </summary>
/// <remarks>
/// <para>
/// DPAPI привязывает блоб к учётной записи Windows, поэтому расшифровать его может только
/// тот же пользователь на той же машине. Для настольного приложения это то, что нужно;
/// на телефоне вместо него ставится свой провайдер (см. <see cref="ISecretBox"/>).
/// </para>
/// <para>
/// Если криптопровайдер недоступен (песочница, урезанное окружение), секрет не теряется:
/// он уходит в <c>plain:</c>-представление. Это хуже защиты, но лучше, чем отказ работать, —
/// и по префиксу видно, что секрет не защищён.
/// </para>
/// </remarks>
public sealed class DpapiSecretBox : ISecretBox
{
    /// <summary>Схема защищённого блоба Windows.</summary>
    public const string DpapiScheme = "dpapi";

    /// <summary>Схема незащищённого представления: base64, без шифрования.</summary>
    public const string PlainScheme = "plain";

    private const int CryptProtectUiForbidden = 0x1;

    public string Scheme => DpapiScheme;

    public string Protect(string plain)
    {
        if (string.IsNullOrEmpty(plain))
            return "";

        var bytes = Encoding.UTF8.GetBytes(plain);

        if (!OperatingSystem.IsWindows())
            return PlainScheme + ":" + Convert.ToBase64String(bytes);

        try
        {
            var input = new DataBlob(bytes);
            try
            {
                if (!CryptProtectData(ref input.Blob, "DoubleHop", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
                        CryptProtectUiForbidden, out var output))
                    throw new CryptographicException(Marshal.GetLastWin32Error());

                try
                {
                    return DpapiScheme + ":" + Convert.ToBase64String(Extract(ref output));
                }
                finally
                {
                    FreeBlob(ref output);
                }
            }
            finally
            {
                input.Dispose();
            }
        }
        catch
        {
            // Урезанное окружение: не теряем функциональность, но помечаем данные
            // как незащищённые.
            return PlainScheme + ":" + Convert.ToBase64String(bytes);
        }
    }

    public bool TryUnprotect(string payload, out string plain)
    {
        plain = "";

        if (string.IsNullOrEmpty(payload))
            return true;

        // Значение без префикса — из файла старого формата, где секреты писались открытым
        // текстом. Считаем его сырым: иначе старые проекты перестали бы открываться.
        var separator = payload.IndexOf(':');
        if (separator < 0)
        {
            plain = payload;
            return true;
        }

        var scheme = payload[..separator];
        var data = payload[(separator + 1)..];

        if (string.Equals(scheme, PlainScheme, StringComparison.Ordinal))
        {
            plain = Encoding.UTF8.GetString(Convert.FromBase64String(data));
            return true;
        }

        if (!string.Equals(scheme, DpapiScheme, StringComparison.Ordinal))
            return false; // закрыт провайдером другой платформы

        if (!OperatingSystem.IsWindows())
            return false; // DPAPI-блоб с другой машины: попросить пароль заново

        var bytes = Convert.FromBase64String(data);
        var input = new DataBlob(bytes);
        try
        {
            if (!CryptUnprotectData(ref input.Blob, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
                    CryptProtectUiForbidden, out var output))
                throw new CryptographicException(Marshal.GetLastWin32Error());

            try
            {
                plain = Encoding.UTF8.GetString(Extract(ref output));
                return true;
            }
            finally
            {
                FreeBlob(ref output);
            }
        }
        finally
        {
            input.Dispose();
        }
    }

    /// <summary>Сообщение для случая, когда DPAPI недоступен: им пользуется <see cref="SecretBox"/>.</summary>
    internal static string UnavailableMessage => Localizer.T("Error.Dpapi.WindowsOnly");

    private static byte[] Extract(ref DATA_BLOB blob)
    {
        var result = new byte[blob.cbData];
        if (blob.cbData > 0 && blob.pbData != IntPtr.Zero)
            Marshal.Copy(blob.pbData, result, 0, blob.cbData);
        return result;
    }

    private static void FreeBlob(ref DATA_BLOB blob)
    {
        if (blob.pbData == IntPtr.Zero) return;

        for (var i = 0; i < blob.cbData; i++)
            Marshal.WriteByte(blob.pbData, i, 0);

        Marshal.FreeHGlobal(blob.pbData);
        blob = default;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DATA_BLOB
    {
        public int cbData;
        public IntPtr pbData;
    }

    private sealed class DataBlob : IDisposable
    {
        public DATA_BLOB Blob;

        public DataBlob(byte[] data)
        {
            var ptr = data.Length > 0 ? Marshal.AllocHGlobal(data.Length) : IntPtr.Zero;
            if (ptr != IntPtr.Zero) Marshal.Copy(data, 0, ptr, data.Length);
            Blob = new DATA_BLOB { cbData = data.Length, pbData = ptr };
        }

        public void Dispose()
        {
            if (Blob.pbData == IntPtr.Zero) return;

            for (var i = 0; i < Blob.cbData; i++)
                Marshal.WriteByte(Blob.pbData, i, 0);

            Marshal.FreeHGlobal(Blob.pbData);
            Blob = default;
        }
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptProtectData(
        ref DATA_BLOB pDataIn,
        string? szDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DATA_BLOB pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CryptUnprotectData(
        ref DATA_BLOB pDataIn,
        IntPtr ppszDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DATA_BLOB pDataOut);
}
