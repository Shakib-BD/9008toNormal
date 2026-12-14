# 9008 to Normal

A simple, clean tool to bring a Qualcomm device out of **EDL / 9008 mode** and reboot it back to the normal system.

It has one job and one button. The interface is light and minimal, inspired by the look of MiFlash, so you don't have to dig through options. Plug in a phone that's stuck in 9008, press **9008 to Normal**, and it reboots to system.

![9008 to Normal](picture.png)

---

## Features

- **One button.** Just **9008 to Normal** — no flashing, no extra modes, nothing to configure.
- **Clean light UI.** A white, modern window instead of the old dark theme.
- **Automatic port detection.** Finds the *Qualcomm HS-USB QDLoader 9008* COM port on its own and shows it with a green indicator.
- **Tidy log.** Short status lines by default (found, rebooting, OK, booted to system). Right-click the log for **Show details** to see the full raw output, **Copy log**, or **Open logs folder**. Every run is also saved to a `logs` folder.
- **Single file.** Ships as one standalone `.exe`. The helper files it needs (`xtool`, loader, reset command) are **AES-encrypted and packed inside** the exe; they're unpacked to a private temp folder at runtime and **deleted automatically** when the tool closes (with a startup sweep to clean up after a crash or force-close).
- **Wide Windows support.** Built 32-bit on **.NET Framework 4.0**, so it runs on **Windows 7 SP1, 8, 8.1, 10 and 11**, on both 32-bit and 64-bit systems.
- **Credit link.** Clickable Telegram credit in the window.

---

## How it works

1. The tool scans Windows for a Qualcomm **HS-USB QDLoader 9008** port (a device in EDL mode).
2. When you press the button, it sends the firehose reset flow to the device (the same proven method as the original tool).
3. The phone receives the reset, leaves 9008 mode, and **boots back into the system**.

If the port is still present right after a reset, it automatically tries again (up to a few passes), just like the original.

### Honest limitation

Some devices enter EDL through a **signed / authorized path** (for example certain newer Xiaomi models such as the Redmi K90). On those, the "boot to EDL" flag is set in a way that only an **authorized/signed loader** can clear. This tool can reset the device, but the phone may come straight back into 9008 until that flag is cleared the proper way. In short: devices that need an authorized EDL session can't be fully freed by this tool alone. For everything else, a single press does the job.

---

## Requirements

- **Windows** 7 SP1 or newer (32-bit or 64-bit).
- The **Qualcomm USB driver** (QDLoader / HS-USB) installed, so the 9008 port shows up.
- Your device in **9008 / EDL mode**.
- .NET Framework 4.x (already included on Windows 8 and newer; on a bare Windows 7 install it once from Microsoft).

> On a very clean Windows 7, the bundled `xtool` may also need the **Microsoft Visual C++ x86 Redistributable**. If the reboot step fails to start there, install that runtime.

---

## Usage

1. Put your device into 9008 / EDL mode.
2. Connect it by USB and wait for the **Qualcomm HS-USB QDLoader 9008** port to appear.
3. Open `9008toNormal.exe`. The detected port shows at the top.
4. Press **9008 to Normal**.
5. The log shows `OK` and the device boots to system.

If a device ever gets stuck, holding **Power + Volume Down** for ~15–20 seconds also forces a restart.

---

## What's new (vs. the original 9008toNormal)

This is a redesign of the original **9008toNormal** tool. Compared to it:

- 🎨 **New light UI** — replaced the old dark MaterialSkin theme with a clean white design.
- 🎯 **Single action** — only the **9008 to Normal** reboot, nothing else.
- 📦 **Single self-contained exe** — the helper files are packed (AES-encrypted) inside one `.exe`; no loose `bin` folder.
- 🧹 **Automatic temp cleanup** — unpacked files are removed on close, with a sweep on next launch after a crash.
- 🧾 **Clean log** — short status lines with an optional full-detail view and saved log files.
- 🖥️ **Wider Windows support** — 32-bit, .NET Framework 4.0, runs from Windows 7 SP1 to 11.
- 🔗 **Telegram credit link** in the window.

---

## Credits

- **Original `9008toNormal`** — created by an **Unknown Myanmar Guy**. Full credit for the original concept and the core reset method.
- **This redesign** — by **[@Shakib_BD](https://t.me/Shakib_BD)** (Telegram).

---

*This tool is provided as-is for legitimate device recovery. Use it only on devices you own or are authorized to service.*

