# THIRD-PARTY-NOTICES

RigSight 自身のコードは MIT License です([LICENSE](LICENSE))。RigSight は下のライブラリを **改変せずに** 使っています。ライセンスの全文は `licenses\` にあります。

RigSight's own code is under the MIT License. It uses the libraries below **unmodified**. Full license texts are in `licenses\`.

## 配布物に入る物 / Distributed with the release

| パッケージ / Package | 版 / Version | 直接・推移 | ライセンス / License | ソース / Source | 全文 / Text |
|---|---|---|---|---|---|
| LibreHardwareMonitorLib | 0.9.6 | 直接 | MPL-2.0 | https://github.com/LibreHardwareMonitor/LibreHardwareMonitor | `licenses/MPL-2.0.txt` |
| DiskInfoToolkit | 1.1.2 | 推移 | MPL-2.0 | https://github.com/Blacktempel/DiskInfoToolkit | `licenses/MPL-2.0.txt` |
| RAMSPDToolkit-NDD | 1.4.2 | 推移 | MPL-2.0 | https://github.com/Blacktempel/RAMSPDToolkit | `licenses/MPL-2.0.txt` |
| BlackSharp.Core | 1.0.7 | 推移 | MPL-2.0 | https://github.com/Blacktempel/BlackSharp | `licenses/BlackSharp-LICENSE.txt` |
| HidSharp | 2.6.4 | 推移 | Apache-2.0 | https://github.com/SeekHisKingdom/HIDSharp | `licenses/HidSharp-LICENSE.txt` |
| Mono.Posix.NETStandard | 1.0.0 | 推移 | MIT(下の注) | https://github.com/mono/mono | `licenses/mono-LICENSE.txt` |
| H.NotifyIcon.Wpf | 2.4.1 | 直接 | MIT | https://github.com/HavenDV/H.NotifyIcon | `licenses/MIT-H.NotifyIcon.txt` |
| H.NotifyIcon | 2.4.1 | 推移 | MIT | https://github.com/HavenDV/H.NotifyIcon | `licenses/MIT-H.NotifyIcon.txt` |
| H.GeneratedIcons.System.Drawing | 2.4.1 | 推移 | MIT | https://github.com/HavenDV/H.NotifyIcon | `licenses/MIT-H.NotifyIcon.txt` |
| Serilog | 4.4.0 | 直接 | Apache-2.0 | https://github.com/serilog/serilog | `licenses/Apache-2.0.txt` |
| Serilog.Sinks.File | 7.0.0 | 直接 | Apache-2.0 | https://github.com/serilog/serilog-sinks-file | `licenses/Apache-2.0.txt` |
| System.Management | 11.0.0 | 直接 | MIT | https://github.com/dotnet/dotnet | `licenses/MIT-dotnet.txt` |
| System.CodeDom | 11.0.0 | 推移 | MIT | https://github.com/dotnet/dotnet | `licenses/MIT-dotnet.txt` |
| System.IO.Ports(と `runtime.*.runtime.native.System.IO.Ports`) | 10.0.3 | 推移 | MIT | https://github.com/dotnet/dotnet | `licenses/MIT-dotnet.txt` |
| System.IO.FileSystem.AccessControl | 5.0.0 | 推移 | MIT | https://github.com/dotnet/runtime | `licenses/MIT-dotnet.txt` |
| Microsoft.Diagnostics.Tracing.TraceEvent(`Microsoft.Diagnostics.FastSerialization`・`Dia2Lib`・`TraceReloggerLib` を含む) | 4.0.2 | 直接 | MIT | https://github.com/microsoft/perfview | `licenses/MIT-perfview.txt` |
| Microsoft.Diagnostics.NETCore.Client | 0.2.661903 | 推移 | MIT | https://github.com/dotnet/diagnostics | `licenses/MIT-dotnet.txt` |
| Microsoft.Extensions.Logging.Abstractions | 8.0.3 | 推移 | MIT | https://github.com/dotnet/runtime | `licenses/MIT-dotnet.txt` |
| Microsoft.Extensions.DependencyInjection.Abstractions | 8.0.2 | 推移 | MIT | https://github.com/dotnet/runtime | `licenses/MIT-dotnet.txt` |
| System.Reflection.TypeExtensions | 4.7.0 | 推移 | MIT | https://github.com/dotnet/corefx | `licenses/MIT-dotnet.txt` |
| .NET ランタイムと Windows Desktop ランタイム(自己完結の配布に含まれる) | 10.0 | — | MIT | https://github.com/dotnet/dotnet | `licenses/MIT-dotnet.txt` |

注: Microsoft.Diagnostics.Tracing.TraceEvent のパッケージに入っているネイティブの DLL(`msdia140.dll`・`KernelTraceControl.dll`)は、RigSight の配布物に入れていません(FPS の計測には使いません)。

Note: the native DLLs that ship inside the Microsoft.Diagnostics.Tracing.TraceEvent package (`msdia140.dll`, `KernelTraceControl.dll`) are not included in the RigSight release; the FPS measurement does not use them.

注: Mono.Posix.NETStandard 1.0.0 のパッケージにはライセンスの式が無く、ライセンスの URL の転送先は mono の LICENSE です。その文書は、ランタイムとクラスライブラリを MIT、一部の第三者のコードを 3 条項 BSD としています。

Note: the Mono.Posix.NETStandard 1.0.0 package has no license expression; its license URL redirects to the mono LICENSE file, which places the runtime and class libraries under MIT and some third-party code under the 3-clause BSD license.

LibreHardwareMonitorLib・DiskInfoToolkit・RAMSPDToolkit-NDD・BlackSharp.Core は MPL 2.0 です。ソースは上の表の配布元から入手できます。

LibreHardwareMonitorLib, DiskInfoToolkit, RAMSPDToolkit-NDD and BlackSharp.Core are under MPL 2.0. Their source code is available from the projects listed above.

## ビルドとテストだけに使う物(配布物には入らない) / Build and test only

| パッケージ / Package | 版 / Version | 直接・推移 | ライセンス / License | ソース / Source |
|---|---|---|---|---|
| Microsoft.CodeAnalysis.BannedApiAnalyzers | 5.6.0 | 直接 | MIT | https://github.com/dotnet/roslyn |
| xunit.v3(`xunit.v3.*`) | 4.0.3 | 直接 | Apache-2.0 | https://github.com/xunit/xunit |
| xunit.analyzers | 2.3.0 | 推移 | Apache-2.0 | https://github.com/xunit/xunit.analyzers |
| NSubstitute | 6.2.0 | 直接 | BSD-3-Clause | https://github.com/nsubstitute/NSubstitute |
| Castle.Core | 5.1.1 | 推移 | Apache-2.0 | https://github.com/castleproject/Core |
| Microsoft.Testing.Platform(`Microsoft.Testing.*`) | 2.5.2 | 推移 | MIT | https://github.com/microsoft/testfx |
| Microsoft.ApplicationInsights | 2.23.0 | 推移 | MIT | https://github.com/Microsoft/ApplicationInsights-dotnet |
| Microsoft.Bcl.AsyncInterfaces | 6.0.0 | 推移 | MIT | https://github.com/dotnet/runtime |
| Microsoft.Win32.Registry | 5.0.0 | 推移 | MIT | https://github.com/dotnet/runtime |
| System.Diagnostics.EventLog | 6.0.0 | 推移 | MIT | https://github.com/dotnet/runtime |
| System.Security.AccessControl | 6.0.1 | 推移 | MIT | https://github.com/dotnet/runtime |

## 同梱しない物 / Not bundled

- **PawnIO**(カーネルドライバ): RigSight は PawnIO を同梱せず、入れることも消すこともしません。入れるかどうかは使う人が決めます。配布元: https://pawnio.eu/
- **PawnIO** (kernel driver): RigSight does not bundle, install or remove PawnIO. Whether to install it is up to you. Source: https://pawnio.eu/
- 書体は Windows に入っている物だけを使い、同梱していません。 / RigSight uses only fonts that ship with Windows and bundles none.
