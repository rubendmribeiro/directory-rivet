# Directory Rivet

Windows desktop app for creating users in Active Directory Domain Services. The window, sidebar and animated drawers share the IIS Rivet design.

## Connect

Use **Connect** to enter the domain's DNS name. Leave the controller field empty to discover a writable domain controller with Active Directory Web Services. The app uses the Windows identity that launched it. If the UAC dialog asks for credentials, use the authorized Windows domain account you use for Active Directory Users and Computers. Directory permissions are delegated independently of local elevation.

When the [Active Directory RSAT tools](https://learn.microsoft.com/windows-server/administration/install-remote-server-administration-tools) are missing, **Connect** installs them locally through Windows and then tries the connection again. If Windows requires a restart or prevents installation, the app shows the next step. Appearance changes apply when selected in **Settings**.

Connection settings are created on first setup under `%LOCALAPPDATA%\Directory Rivet`. The app uses Windows authentication and keeps no copy of the account credentials or the temporary passwords.

## Create users

**Users** shows regular Active Directory user accounts, including disabled users and users without a mailbox. Built-in system accounts, technical or resource Exchange mailboxes, and the default Web Deploy and Entra Connect service accounts are filtered out.

The **+** button opens a drawer with **General**, **Groups** and **Computer** tabs. Set the destination OU or container and a temporary password. The new user changes that password on first sign-in. Select existing groups and an optional unassigned computer. Open an existing user to edit their profile or direct group memberships. The user's **Computers** tab also supports new assignments.

The **User logon name** field combines the account name and a UPN suffix. The app reads available suffixes from the connected domain, forest and selected OU. Each user has a menu to open their details, enable or disable the account, or delete it after confirmation.

**Computers** lists directory computer accounts, their enabled state and their assignment count. Open a computer to view or remove its [Managed by assignment](https://learn.microsoft.com/windows/win32/adschema/a-managedby). Active Directory stores one manager per computer. Sign-in permissions and endpoint enrollment are controlled separately.

The **+** button in **Computers** creates a computer account in the chosen OU or container. Joining the physical computer to the domain is a separate step.

## Microsoft Entra Connect

By default, sync uses the local Entra Connect installation if this computer belongs to the connected domain. Otherwise, it runs on the connected domain controller. If Entra Connect runs elsewhere, expand **Use a different sync server** in **Settings** and enter its DNS name. Enter `.` to select this computer explicitly. Remote sync uses Windows PowerShell remoting with Kerberos and requires access to the server and its ADSync commands.

Use the toolbar sync button or enable sync after user creation. The app reports when Entra Connect accepts a [delta sync cycle](https://learn.microsoft.com/entra/identity/hybrid/connect/how-to-connect-sync-feature-scheduler). Export timing and OU filtering follow the existing Entra Connect configuration.

## Build

```powershell
dotnet build -c Release
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true
```

Heroicons are distributed under their [MIT license](Assets/Heroicons-LICENSE.txt).
