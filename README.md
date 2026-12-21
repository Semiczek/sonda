# Sonda

**[Česky – popis, stažení a návod](README.cs.md)** · **English** · [Download for Windows](https://github.com/Semiczek/sonda/releases/tag/v2.0.0-beta.1) · [JSPD Tech](https://jspdtech.cz/)

Find out what Windows saw when you plugged in a USB device, which apps are busy, and how fast your laptop is draining its battery. Sonda is a portable Windows app with an optional battery saver. It runs locally without an installer, account, extra driver or background service.

Sonda ukáže připojená zařízení, krátká odpojení USB, odběr z baterie a dostupné údaje procesoru i grafické karty. Umožňuje také dočasně omezit výkon pro práci na baterii.

![Sonda laptop dashboard with example battery, CPU and GPU readings](docs/laptop-en.png)

*The screenshots use simulated devices and readings.*

## Get started

1. Download [Sonda for Windows](https://github.com/Semiczek/sonda/releases/download/v2.0.0-beta.1/Sonda-2.0.0-beta.1-windows.zip) and extract the ZIP.
2. Run `Sonda-2.0.exe` on Windows 10 or 11 with .NET Framework 4.8. The beta is unsigned. The release includes SHA-256 checksums.
3. On **Laptop**, watch the battery and CPU. Select **Read** for NVIDIA only when you need it. Polling a sleeping GPU can increase its power use.

To verify the ZIP before extraction, run `Get-FileHash .\Sonda-2.0.0-beta.1-windows.zip -Algorithm SHA256` in the download directory and compare the hash with [SHA256SUMS.txt](https://github.com/Semiczek/sonda/releases/download/v2.0.0-beta.1/SHA256SUMS.txt).

The interface uses Czech on Czech Windows and English elsewhere. Start with `--cs` or `--en` to override. Numbers and dates follow the system's regional settings.

## Diagnose an intermittent USB connection

Open **USB**, click **Start test** and connect the device within 30 seconds. **Events** records arrivals, removals and port changes even if the device disappears before you can click it. Select a row for the reported vendor and product IDs, driver and location. **Past USB devices** shows disconnected devices that Windows remembers.

![USB inventory with a simulated test card reader](docs/devices-en.png)

- **USB ports** lists logical hub ports. Several rows can correspond to one physical connector. A device that only charges may never appear.
- **Power** can request a standard USB descriptor. The maximum current is a declaration for the active configuration. Sonda cannot measure real-time cable current, USB Power Delivery negotiation or wall power.
- For a rough estimate, compare three 30-second battery readings with the device disconnected, connected, then disconnected. Keep the screen brightness and workload steady. The app flags inconclusive changes.

## Laptop power and Ultra saver

**Laptop** shows battery power, CPU package and core readings where Intel RAPL counters are available, optional NVIDIA NVML readings, RAM usage, disk activity, display settings and CPU use by application. Core power is already included in package power. A dash means no usable reading. Estimated runtime uses recent discharge readings and changes with the workload.

**Ultra saver is optional and experimental.** The app changes Windows settings only after you opt in, or when recovering a previous session. To try it, select **Arm for battery** on AC and leave Sonda open, or **Enable saver** on battery. Check for **Active**.

- Sonda duplicates the current power plan. On battery it caps maximum CPU state at 70% or less, disables boost, requests energy saving and sets a display timeout of at most two minutes.
- Optionally cap brightness at 35% and switch a supported single internal panel to 60 Hz. The screen may go blank briefly. Existing lower brightness is preserved.
- Select **Restore plan**, reconnect AC or exit normally to restore the previous plan. If you manually select another plan, Sonda respects your selection. Changes to display settings can depend on the driver.
- After an unexpected exit, reopen Sonda under the same Windows account. It attempts recovery using a protected record at `%LOCALAPPDATA%\Sonda\ultra-v2.bin`. If needed, choose the original plan in Windows Power Options and check the display settings manually.

The battery saver was tested against simulated power plans, including rollback and recovery. Hardware tests covered read-only monitoring. No live plan switch or battery-life improvement is claimed for this beta.

## Privacy and support

The event log keeps up to 3,000 changes in memory. Power exports cover up to 24 hours of the current session. CSV export omits the full device instance path and application names, but device names can still identify people. **Copy details** includes the full instance ID, which can contain a serial number. Redact identifying information before filing an [issue](https://github.com/Semiczek/sonda/issues).

## Build and test

This source build includes fixes after v2.0.0-beta.1. The notebook CSV leaves an unknown power source blank, the dashboard shows NVIDIA energy even when CPU energy counters are unavailable, and a comparison rejects an expired pause before starting the next step. The published ZIP still contains the original beta.

On 64-bit Windows with .NET Framework 4.8, run these commands from the repository root in PowerShell.

~~~powershell
.\build.ps1
.\build.ps1 -Test
.\bin\Sonda.Test.exe ui --en
.\bin\Sonda.Test.exe ui --cs
.\bin\Sonda.Test.exe journal
.\bin\Sonda.Test.exe live
~~~

The UI tests render sample screenshots into the output directory. The journal test uses a mock plan. The optional live test reads the device inventory and exercises the 30-second timer with power-plan management disabled.

[Windows checks](.github/workflows/windows.yml) build both executables and run the journal and bilingual UI tests on pull requests and pushes to `main`. Run the live test separately on the Windows device of interest.

## Credits and terms

Created by [JSPD Tech](https://jspdtech.cz/). Free for personal and business use under the [Diriqo Attribution License](LICENSE). Keep the license with copies and mark modifications. Paid distribution requires visible [Diriqo](https://www.diriqo.com/) credit before purchase and in the product or its documentation. You can charge for diagnostic work without selling the app.

*Sláva Diriqo!* An optional Czech cheer, entirely up to you.
