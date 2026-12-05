<p align="center">
  <img src="assets/branding/crystalui-icon-1024.png" width="112" alt="CrystalUI">
</p>

<h1 align="center">CrystalUI</h1>

<p align="center">A light, floating dock for Windows 10 and 11.<br>
Smoked glass, a macOS-style dock and its own Start menu, in about 400 KB.</p>

<p align="center">
  <a href="https://github.com/limah777/CrystalUI/releases/latest">Download</a> ·
  <a href="#building">Build from source</a> ·
  <a href="#leia-em-português">Português</a>
</p>

![CrystalUI](docs/screenshots/hero.png)

## What it does

CrystalUI hides the Windows taskbar and puts a floating dock in its place.

- **Dock**: big icons that magnify under the cursor, the app name above it, and a dot under running apps. There's a compact bar style too, if you prefer something closer to the Windows taskbar.
- **Start menu**: a greeting, search across apps and recent files, pinned apps, recent files, quick folders and a small overview of your PC (disk, memory, battery, uptime). The Windows key opens it. The real Start menu is still one click away in the power menu.
- **Everything you need from a taskbar**: pinning and drag to reorder, background (tray) apps, volume, network, battery, clock and date, auto-hide, and full-screen detection.
- **The rest of Windows**, each one optional under Settings > Windows:
  - **Alt+Tab** with live previews of every window.
  - **Volume and brightness pop-up** in the same glass, instead of the Windows one.
  - **Open out of the dock**: when an app opens or comes back from minimized, a glass frame grows from its dock icon into the window.
  - **Desktop widgets**: clock, what's playing, processor, memory, battery and disk, and the weather for a city you pick ([Open-Meteo](https://open-meteo.com), which only receives that city).
- **Looks**: glass opacity, corner radius, three accent colors (ice, amber and mint), icon size, position (top or bottom) and more.
- **Light**: written in C# on WPF and the .NET Framework 4.8 that already ships with Windows. No runtime to install, no Electron.

Clicking an app that lives in the tray brings its window back instead of starting a second copy.

<p align="center">
  <img src="docs/screenshots/start.png" width="49%" alt="Start menu">
  <img src="docs/screenshots/dock.png" width="49%" alt="Dock magnification">
</p>
<p align="center">
  <img src="docs/screenshots/settings.png" width="70%" alt="Settings">
</p>

## Install

Grab `CrystalUI-Setup.exe` from the [latest release](https://github.com/limah777/CrystalUI/releases/latest) and run it.

- It installs per user, in `%LOCALAPPDATA%\Programs\CrystalUI`, so it doesn't need admin rights.
- You can uninstall it from *Settings > Apps* like any other app.

The first launch opens the settings window. Running the exe again while CrystalUI is open brings the settings back.

## Is the taskbar safe?

Yes. CrystalUI saves the taskbar state before touching it and gives it back:

- when you quit;
- with **Ctrl + Alt + Shift + R**, at any time;
- on sign-out;
- when a small guardian process notices CrystalUI was killed;
- on the next launch, if anything is left over.

## Command line

```
CrystalUI.exe --settings <page>   general, look, behavior, windows, shortcuts, integrations, advanced, about
CrystalUI.exe --start             toggle the Start menu
CrystalUI.exe --restore           give the Windows taskbar back
CrystalUI.exe --export-brand dir  regenerate the icon set
```

## Building

You need the C# compiler from [Visual Studio Build Tools](https://visualstudio.microsoft.com/downloads/#build-tools-for-visual-studio-2022) (".NET desktop build tools" workload). The .NET Framework 4.8 is already part of Windows.

```
build.cmd        builds bin\CrystalUI.exe and bin\CrystalUI-Setup.exe
build.cmd app    builds only the app
build.cmd setup  builds only the installer (from the existing bin\CrystalUI.exe)
```

The project layout:

- `src/` is the app.
  - All the UI is built in code (no XAML).
  - Colors, radii and type sizes live in `Ui.cs` under `Tokens`.
- `setup/` is the installer.
  - It's a small WPF app with `CrystalUI.exe` embedded.
- `assets/` has the icon and the Manrope font.
  - The icon is drawn from the vector in `src/Brand.cs`.
  - Manrope is under the SIL Open Font License.

## Notes

- The interface comes in English and Brazilian Portuguese. It follows the Windows display language, and you can pick one under Settings > General.
- Everything under Settings > Windows is done from inside the app: no system files or themes are touched, and it all goes back to normal when you turn it off or quit.
- The volume keys are handled by CrystalUI, so the Windows volume flyout doesn't show. Brightness keys are handled by the laptop itself, so on some laptops the Windows brightness pop-up still shows next to CrystalUI's.
- With the compact bar and blur turned on, Windows only rounds the bar's corners up to 8 px. The dock style draws its own glass, so any radius works there.

## License

[MIT](LICENSE). Manrope is under the [SIL Open Font License](assets/fonts/OFL.txt).

---

## Leia em português

O CrystalUI esconde a barra de tarefas do Windows e coloca uma dock flutuante no lugar.

- **Dock**: ícones grandes que crescem sob o cursor, com o nome do app e um ponto nos apps abertos.
- **Menu Iniciar**: pesquisa, fixados, arquivos recentes, pastas e um resumo do PC.
- **Barra**: bandeja, volume, rede, bateria e relógio.
- **O resto do Windows** (opcional, em Configurações > Windows): Alt+Tab com prévia das janelas, aviso de volume e brilho de vidro, apps que abrem saindo da dock e widgets na área de trabalho (relógio, música, PC e clima).
- **Leve e personalizável**.

**Instalação.** Baixe o `CrystalUI-Setup.exe` na [última versão](https://github.com/limah777/CrystalUI/releases/latest) e execute.
- Não precisa de administrador.
- Para desinstalar, use *Configurações > Aplicativos*.

**Barra do Windows.** Se algo der errado, **Ctrl + Alt + Shift + R** devolve a barra original na hora.

**Compilar.** Rode `build.cmd`. Precisa do Visual Studio Build Tools.
