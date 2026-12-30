# Native network dependency inventory

Pinned sources are fetched by `scripts/build-network.ps1`; no prebuilt codec package or invented package identifier is used. Upstream sources are unmodified. License texts copied verbatim from these checkouts are in `licenses/`.

| Component | Source revision | License |
|---|---|---|
| libdatachannel 0.24.6 | `6b1e2e620f1e37f0eafeee702eaea0043cb305fd` | MPL-2.0 |
| Mbed TLS 3.6.7 | `068ff080b369adfac81509f9b57b2afabaf82dc5` | Apache-2.0 OR GPL-2.0-or-later; choose Apache-2.0 for this build |
| libjuice | `b89c792e3612faf2f12cf35bcc56857313a06be3` | MPL-2.0 |
| libSRTP | `24b3bf8f19b6f5ab4cd2bcceb4f4064efca86fd5` | BSD-style Cisco license |
| usrsctp | `fec583d54493f879d2ae44a743423bf8a04371ab` | BSD-style; preserve file-level notices |
| nlohmann/json | `55f93686c01528224f448c19128836e7df245f72` | MIT |
| plog | `94899e0b926ac1b0f4750bfbd495167b4a6ae9ef` | MIT |

Mbed TLS's pinned framework submodule is `dde0c4a0e448a0552f18817dcea633bb851fd288` (build tooling). Its bundled third-party source files retain their own notices; include a complete source/notice inventory when packaging, including any enabled Everest/HACL or p256-m implementation. The current default libraries include their targets; unused cryptographic paths are not claimed to execute. `licenses/mbedtls.txt` contains the upstream dual-license document, not a new license grant from ThreeTView.

MPL-covered files and modifications require appropriate source availability and notices when distributing covered executable forms; static linking does not remove these obligations. Preserve BSD/MIT/Apache notices and applicable NOTICE files. Review the complete dependency source bundle and exact enabled configuration before commercial distribution. This inventory is preparation, not commercial license/patent clearance. Windows Media Foundation H.264 usage does not itself establish all commercial distribution/patent rights.

Managed tests use xUnit 2.9.3, xunit.runner.visualstudio 4.0.1 and Microsoft.NET.Test.Sdk 18.11.0 (actual restored NuGet packages); these are development/test dependencies, not network media frameworks. The build SDK and signaling service use .NET 10. The Windows client installers bundle Microsoft.NETCore.App and Microsoft.WindowsDesktop.App 3.1.32. Client compatibility uses Polyfill 12.2.0 (MIT) and the .NET Standard assets of System.Text.Json, System.Net.Http.Json and System.Threading.Channels 10.0.16 (MIT). Windows SDK/system DLLs remain system prerequisites.

Build tooling also includes Inno Setup 6 (compiler `ISCC.exe`) to produce the per-user installer. The compiler is not redistributed with ThreeTView; only the generated `3TView-Setup.exe` is shipped. Inno Setup is copyright Jordan Russell and Martijn Laan and permits commercial use; the full terms and distribution notes are recorded in `installer/README-VI.md`. The Vietnamese installer messages come from the upstream `Files/Languages/Unofficial/Vietnamese.isl` translation by memecoder and retain their attribution header.

Primary upstream references: [libdatachannel source and license](https://github.com/paullouisageneau/libdatachannel/tree/6b1e2e620f1e37f0eafeee702eaea0043cb305fd), [Mbed TLS source and license](https://github.com/Mbed-TLS/mbedtls/tree/068ff080b369adfac81509f9b57b2afabaf82dc5). The pinned libdatachannel 0.24.6 includes the upstream Mbed TLS DTLS fingerprint-verification fix; do not downgrade to a previous release for this configuration.

No code signing, installer, dependency vulnerability service, automatic update or TURN deployment has been qualified. These remain commercial release gates.
