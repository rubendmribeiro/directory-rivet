# Directory Rivet

Windows desktop app for creating users in Active Directory Domain Services. The window, sidebar and animated drawers share the IIS Rivet design.

## Connect

Use **Connect** to enter the domain's DNS name. Leave the controller field empty to discover a writable domain controller with Active Directory Web Services. The app uses the Windows identity that launched it. If the UAC dialog asks for credentials, use the authorized Windows domain account you use for Active Directory Users and Computers. Directory permissions are delegated independently of local elevation.

When the [Active Directory RSAT tools](https://learn.microsoft.com/windows-server/administration/install-remote-server-administration-tools) are missing, **Connect** installs them locally through Windows and then tries the connection again. If Windows requires a restart or prevents installation, the app shows the next step. Appearance changes apply when selected in **Settings**.

Connection settings are created on first setup under `%LOCALAPPDATA%\Directory Rivet`. The app uses Windows authentication and keeps no copy of the account credentials or the temporary passwords.

## Create users

The **+** button opens a drawer with **General**, **Groups** and **Computer** tabs. Set the destination OU or container and a temporary password. The new user changes that password on first sign-in. Select existing groups and an optional unassigned computer. Existing accounts also have a **Computers** tab for new assignments.

The **User logon name** field combines the account name and a UPN suffix. The app reads available suffixes from the connected domain, forest and selected OU. Each user has a menu to open their details, enable or disable the account, or delete it after confirmation.

Computer assignment writes the [Managed by attribute](https://learn.microsoft.com/windows/win32/adschema/a-managedby) on the computer's AD object. An occupied assignment requires separate administrative review. The association records who manages the device. Sign-in permissions and endpoint enrollment are controlled separately.

## Microsoft Entra Connect

In **Settings**, enter the active Entra Connect Sync server's DNS name. Enter `.` if ADSync runs on the same computer. Remote sync uses Windows PowerShell remoting with Kerberos and requires access to the server and its ADSync commands.

Use the toolbar sync button or enable sync after user creation. The app reports when Entra Connect accepts a [delta sync cycle](https://learn.microsoft.com/entra/identity/hybrid/connect/how-to-connect-sync-feature-scheduler). Export timing and OU filtering follow the existing Entra Connect configuration.

## Build

```powershell
dotnet build -c Release
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

Heroicons are distributed under their [MIT license](Assets/Heroicons-LICENSE.txt).
