# References

Other Asheron's Call clients worth studying. All target AC1 unless noted. This project is AGPL-3.0, so check the license before copying code.

## Retail client

| Project | Language | License | Description |
|---|---|---|---|
| [acclient-AI-RE](https://github.com/Mag-nus/acclient-AI-RE) | C (decompiled), Markdown | MIT | Reverse-engineering notes on the 2013 and final 2015 retail `acclient.exe`: networking, messages, login, timeouts, arguments, slash commands. **The reference for client behavior.** Local copy: `../acclient-AI-RE`. |

## Modern AI clients

| Project | Language | License | Description |
|---|---|---|---|
| [OpenAC](https://github.com/eriknihlen/OpenAC) | Rust | MIT | Full graphical client that aims to match retail behavior. Plays on ACE servers, runs many sessions per process (windowed or headless), and supports WebAssembly plugins. An earlier C# version is on its `deprecated` branch. |
| [Dereth](https://github.com/dereth-network/dereth) | Rust | MIT | Reimplementation of the final retail client for desktop and browser, plus a server ported from ACE, a world builder and a launcher. Early AC2 versions of each. |
| [Holtburger](https://github.com/merklejerk/holtburger) | Rust, TypeScript | AGPL-3.0 | Redesigned client that departs from retail on purpose. A Rust core drives a 3D desktop app (Electron, WebGL2) and a terminal client with JavaScript scripting for bots. **Its terminal client (`apps/holtburger-cli`, ratatui) is the model for Mag-ACClient-tui's interface**: see the [TUI plan](Mag-ACClient-tui.md#the-model-holtburgers-terminal-client). |
| [AC2_Rusted](https://github.com/CrimsonMage/AC2_Rusted) | Rust | AGPL-3.0 | **Asheron's Call 2** client ported from the retail AC2 client. Reads the AC2 dat files and speaks the AC2 protocol. |
| [Pyreal](https://github.com/jacobjohnston/pyreal) | Rust | MIT | Experimental fork of Dereth focused on new graphics: lighting, weather, water. |
| [Vitaeum](https://github.com/CrimsonMage/Vitaeum_AC) | Rust | Unclear | Cross-platform client that aims to match retail behavior. The repo has only the website and launcher downloads; the source isn't public. |
| [gromnie](https://github.com/amoeba/gromnie) | Rust | MIT | Headless client library that needs no dat files. Comes with a terminal client, scripting, a Discord chat bridge, a load tester and a browser client. Started as a port of actestclient. |
| [acswarm](https://github.com/enknamel/acswarm) | Rust | GPL-3.0 | Graphical client built for ACE. Can play on its own (fighting, looting, buffing, fellowships), with many sessions per process. |

## Older clients

| Project | Language | License | Description |
|---|---|---|---|
| [actestclient](https://github.com/paradoxlost/actestclient) | C# | None | Console test client (.NET Core 2.1): networking, a terminal UI and Python scripting, no rendering. The closest to this project's language. With no license, it's for reading only. |
| [AC2D](https://github.com/deregtd/AC2D) | C++ | GPL-2.0 | Windows client using OpenGL: networking, terrain and model rendering, and its own UI. An AC1 client despite the name. |
| [Bael'Zharon's Respite (bzr)](https://github.com/a409197988/bzr) | C++ | GPL-2.0 | Cross-platform client using OpenGL and SDL2. Reads the dat files, renders terrain, buildings and models, and has a networking layer. |
