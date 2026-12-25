## DoubleHop __VERSION__

В релизе четыре архива: две архитектуры × два вида сборки.

| Архив | Размер | Что нужно на ПК |
|---|---|---|
| `DoubleHop-__VERSION__-win-x64-self-contained.zip` | __SIZE_SELF64__ МБ | **ничего**: .NET уже внутри |
| `DoubleHop-__VERSION__-win-x64-framework-dependent.zip` | __SIZE_FX64__ МБ | .NET Desktop Runtime 10.0 **x64** |
| `DoubleHop-__VERSION__-win-x86-self-contained.zip` | __SIZE_SELF86__ МБ | **ничего**: .NET уже внутри |
| `DoubleHop-__VERSION__-win-x86-framework-dependent.zip` | __SIZE_FX86__ МБ | .NET Desktop Runtime 10.0 **x86** |

В большинстве случаев нужен **x64** — обычная 64-битная Windows. **x86** берут только для
32-битной Windows или когда 32-разрядный процесс требуется по другим причинам.

Не хотите ничего доустанавливать — берите **self-contained**: распакуйте и запустите
`DoubleHop2.exe`. Если .NET Desktop Runtime 10.0 уже стоит
(https://dotnet.microsoft.com/download/dotnet/10.0 → *Desktop Runtime*), берите
**framework-dependent**: он в десять с лишним раз меньше. Разрядность рантайма должна
совпадать с разрядностью архива: 32-разрядная сборка не запустится на x64-рантайме.

### После распаковки

1. Запустите `DoubleHop2.exe` — установка не требуется.
2. Язык интерфейса переключается флагом в правом верхнем углу. Файлы языков лежат в папке
   `Languages` рядом с исполняемым файлом: новый язык можно положить туда же, без пересборки.
3. Для работы нужны серверы с Linux и доступом по SSH (root или пользователь с `sudo`).
   Docker и ufw ставятся шагами пайпа, если их нет.

### Контрольные суммы

```
SHA256 x64 self-contained      __SHA_SELF64__
SHA256 x64 framework-dependent __SHA_FX64__
SHA256 x86 self-contained      __SHA_SELF86__
SHA256 x86 framework-dependent __SHA_FX86__
```

---

**EN:** Four archives: two architectures × two build kinds.

| Archive | Size | Requires on the PC |
|---|---|---|
| `...-win-x64-self-contained.zip` | __SIZE_SELF64__ MB | nothing — the .NET runtime is bundled |
| `...-win-x64-framework-dependent.zip` | __SIZE_FX64__ MB | .NET Desktop Runtime 10.0 **x64** |
| `...-win-x86-self-contained.zip` | __SIZE_SELF86__ MB | nothing — the .NET runtime is bundled |
| `...-win-x86-framework-dependent.zip` | __SIZE_FX86__ MB | .NET Desktop Runtime 10.0 **x86** |

Most users want **x64** — a regular 64-bit Windows. Take **x86** only for 32-bit Windows or
when a 32-bit process is required for other reasons.

Take **self-contained** if you do not want to install anything: unzip and run `DoubleHop2.exe`.
If .NET Desktop Runtime 10.0 is already installed, take **framework-dependent** — it is more
than ten times smaller. The runtime bitness must match the archive bitness: a 32-bit build does
not start on an x64 runtime. The interface language is switched by the flag in the top right
corner; language files live in the `Languages` folder next to the executable and new ones can be
added without a rebuild. Requires Linux servers reachable over SSH.

```
SHA256 x64 self-contained      __SHA_SELF64__
SHA256 x64 framework-dependent __SHA_FX64__
SHA256 x86 self-contained      __SHA_SELF86__
SHA256 x86 framework-dependent __SHA_FX86__
```
