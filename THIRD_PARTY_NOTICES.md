# Third-party components

The Windows installer includes a frozen Python service. Its bundled components include [CPython](https://www.python.org/), [pywin32](https://github.com/mhammond/pywin32), and the [PyInstaller bootloader](https://pyinstaller.org/). The desktop executable uses the [Windows Service Controller package](https://www.nuget.org/packages/System.ServiceProcess.ServiceController) and runs on the separately installed .NET Desktop Runtime.

The build collects the applicable notices into **Licenses** in the installed application directory. Inno Setup is the installer compiler. The server runs the [official Python container image](https://hub.docker.com/_/python).
