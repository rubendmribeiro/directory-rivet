param([string] $RequestJson)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Console]::OutputEncoding = [System.Text.UTF8Encoding]::new($false)

function Escape-LdapValue([string] $value) {
    $value.Replace('\', '\5c').Replace('*', '\2a').Replace('(', '\28').Replace(')', '\29').Replace([string][char]0, '\00')
}

function Convert-DirectoryUser($user) {
    @{
        Id = [string]$user.ObjectGUID; Name = [string]$user.Name; Display = [string]$user.DisplayName
        Login = [string]$user.SamAccountName; Upn = [string]$user.UserPrincipalName; Email = [string]$user.mail
        Enabled = [bool]$user.Enabled
    }
}

function Convert-DirectoryGroup($group) {
    @{ Id = [string]$group.ObjectGUID; Name = [string]$group.Name; Dn = [string]$group.DistinguishedName; Category = [string]$group.GroupCategory }
}

function Convert-DirectoryComputer($computer) {
    @{ Id = [string]$computer.ObjectGUID; Name = [string]$computer.Name; Dns = [string]$computer.DNSHostName; ManagedBy = [string]$computer.ManagedBy }
}

function Set-DirectoryAssignment([guid] $computerId, [string] $userDn) {
    $computer = Get-ADComputer -Identity $computerId -Server $server -Properties ManagedBy
    if ($computer.ManagedBy -eq $userDn) { return }
    if ($computer.ManagedBy) { throw 'This computer already has a Managed by assignment.' }
    # LDAP Add on a single-valued attribute fails if another writer assigned it first.
    Set-ADComputer -Identity $computerId -Server $server -Add @{ managedBy = $userDn }
}

function Start-DirectorySync([string] $syncServer) {
    $start = {
        $ErrorActionPreference = 'Stop'
        $module = Join-Path ([Environment]::GetFolderPath('ProgramFiles')) 'Microsoft Azure AD Sync\Bin\ADSync\ADSync.psd1'
        if (-not (Test-Path -LiteralPath $module -PathType Leaf)) {
            throw 'The ADSync module is missing. Configure the active Microsoft Entra Connect Sync server.'
        }
        Import-Module -Name $module
        $scheduler = Get-ADSyncScheduler
        if ($scheduler.StagingModeEnabled) { throw 'This Entra Connect server is in staging mode.' }
        if ($scheduler.SyncCycleInProgress) { throw 'An Entra Connect sync cycle is already running.' }
        $cycle = Start-ADSyncSyncCycle -PolicyType Delta
        if ($cycle.Result -ne 'Success') { throw ('Entra Connect sync was not started: ' + $cycle.Result) }
    }
    if ($syncServer -eq '.') { & $start }
    else { Invoke-Command -ComputerName $syncServer -Authentication Kerberos -ScriptBlock $start }
}

function Install-DirectoryTools([string] $module) {
    if (Test-Path -LiteralPath $module -PathType Leaf) { return }
    $installationType = Get-ItemPropertyValue -LiteralPath 'HKLM:\SOFTWARE\Microsoft\Windows NT\CurrentVersion' -Name InstallationType
    try {
        switch -Wildcard ($installationType) {
            'Client' {
                $capability = 'Rsat.ActiveDirectory.DS-LDS.Tools~~~~0.0.1.0'
                $result = Add-WindowsCapability -Online -Name $capability -WarningAction SilentlyContinue
                $restart = $result.RestartNeeded
            }
            'Server*' {
                $result = Install-WindowsFeature -Name RSAT-AD-PowerShell -WarningAction SilentlyContinue
                if (-not $result.Success) { throw ('Server Manager returned ' + $result.ExitCode + '.') }
                $restart = $result.RestartNeeded -eq 'Yes' -or $result.ExitCode -eq 'SuccessRestartRequired'
            }
            default { throw 'This Windows installation does not support automatic RSAT setup.' }
        }
    } catch {
        throw ('Windows could not install the Active Directory RSAT tools. ' + $_.Exception.Message)
    }
    if ($restart) { throw 'Windows requires a restart to finish installing the Active Directory tools. Restart Windows, then select Connect.' }
    if (-not (Test-Path -LiteralPath $module -PathType Leaf)) {
        throw 'Windows did not make the Active Directory tools available. Check the Windows optional features, then select Connect.'
    }
}

try {
    $request = $RequestJson | ConvertFrom-Json
    $server = [string]$request.Controller
    $module = Join-Path $PSHOME 'Modules\ActiveDirectory\ActiveDirectory.psd1'
    if ($request.Action -notin @('sync', 'install-rsat')) {
        if (-not (Test-Path -LiteralPath $module -PathType Leaf)) {
            ConvertTo-Json -InputObject @{
                ErrorCode = 'missing-rsat'; Error = 'Select Connect to install the Active Directory tools on this computer.'
            } -Compress
            return
        }
        Import-Module -Name $module
    }
    $result = switch ($request.Action) {
        'install-rsat' {
            Install-DirectoryTools $module
            @{}
        }
        'connect' {
            $controller = if ($server) { Get-ADDomainController -Identity $server -Server $server }
                else { Get-ADDomainController -Discover -DomainName $request.Domain -Writable -Service ADWS }
            if ($controller.IsReadOnly | Select-Object -First 1) { throw 'Choose a writable domain controller.' }
            $server = [string]($controller.HostName | Select-Object -First 1)
            if ([string]::IsNullOrWhiteSpace($server)) { throw 'The domain controller did not return a DNS name.' }
            $root = Get-ADRootDSE -Server $server
            $domain = Get-ADDomain -Identity $request.Domain -Server $server
            if ($root.DefaultNamingContext -ne $domain.DistinguishedName) { throw 'The controller belongs to a different domain.' }
            $forest = Get-ADForest -Server $server
            @{
                Domain = $domain.DNSRoot; Controller = $server; DefaultContainer = $domain.UsersContainer
                UpnSuffixes = @(@($domain.DNSRoot; $forest.UPNSuffixes) | Where-Object { $_ } | Select-Object -Unique)
            }
        }
        'users' {
            $rows = @(Get-ADUser -Filter '*' -Server $server -Properties DisplayName, mail |
                ForEach-Object { Convert-DirectoryUser $_ })
            @{ Items = $rows }
        }
        'choices' {
            $groups = @(Get-ADGroup -Filter '*' -Server $server | ForEach-Object { Convert-DirectoryGroup $_ })
            $computers = @(Get-ADComputer -Filter '*' -Server $server -Properties DNSHostName, ManagedBy |
                ForEach-Object { Convert-DirectoryComputer $_ })
            $ous = @(Get-ADOrganizationalUnit -Filter '*' -Server $server -Properties uPNSuffixes |
                ForEach-Object { @{ Name = $_.Name; Dn = $_.DistinguishedName; UpnSuffixes = @($_.uPNSuffixes | Where-Object { $_ }) } })
            if ($request.DefaultContainer -notin $ous.Dn) {
                $container = Get-ADObject -Identity $request.DefaultContainer -Server $server
                $ous += @{ Name = $container.Name; Dn = $container.DistinguishedName; UpnSuffixes = @() }
            }
            @{ Groups = $groups; Computers = $computers; Containers = $ous }
        }
        'details' {
            $user = Get-ADUser -Identity ([guid]$request.User) -Server $server -Properties DisplayName, mail, memberOf, primaryGroupID
            $groups = @(
                foreach ($dn in $user.memberOf) { Convert-DirectoryGroup (Get-ADGroup -Identity $dn -Server $server) }
                if ($user.primaryGroupID) {
                    $primary = $user.SID.AccountDomainSid.Value + '-' + $user.primaryGroupID
                    Convert-DirectoryGroup (Get-ADGroup -Identity $primary -Server $server)
                }
            )
            $owner = Escape-LdapValue $user.DistinguishedName
            $computers = @(Get-ADComputer -LDAPFilter "(managedBy=$owner)" -Server $server -Properties DNSHostName, ManagedBy |
                ForEach-Object { Convert-DirectoryComputer $_ })
            @{ User = (Convert-DirectoryUser $user); Dn = $user.DistinguishedName; Groups = $groups; Computers = $computers }
        }
        'create' {
            $newUser = $request.User
            $cn = if ($newUser.Display.Length -le 64) { $newUser.Display } else { $newUser.Login }
            $properties = @{
                Name = $cn; GivenName = $newUser.First; Surname = $newUser.Last; DisplayName = $newUser.Display
                SamAccountName = $newUser.Login; UserPrincipalName = $newUser.Login + '@' + $newUser.Suffix
                EmailAddress = $newUser.Email; Path = $newUser.Container; Server = $server
            }
            $issues = [System.Collections.Generic.List[string]]::new()
            $password = [securestring]::new()
            try {
                foreach ($character in $newUser.Password.ToCharArray()) { $password.AppendChar($character) }
                $password.MakeReadOnly()
                $newUser.Password = $null
                $created = New-ADUser @properties -Enabled $false -PassThru
                try {
                    Set-ADAccountPassword -Identity $created.ObjectGUID -Server $server -Reset -NewPassword $password
                    Set-ADUser -Identity $created.ObjectGUID -Server $server -ChangePasswordAtLogon $true
                    Enable-ADAccount -Identity $created.ObjectGUID -Server $server
                } catch {
                    $issues.Add('Account created. Password setup or activation failed: ' + $_.Exception.Message)
                }
            } finally { $password.Dispose() }
            if ($issues.Count -eq 0) {
                foreach ($id in $newUser.Groups) {
                    $group = $null
                    try {
                        $group = Get-ADGroup -Identity ([guid]$id) -Server $server
                        # Domain Users is already the primary group for new AD users.
                        if ($group.SID -and $group.SID.Value.EndsWith('-513')) { continue }
                        Add-ADGroupMember -Identity $group.ObjectGUID -Members $created.DistinguishedName -Server $server
                    } catch {
                        $label = if ($group) { $group.Name } else { $id }
                        $issues.Add('Group ' + $label + ': ' + $_.Exception.Message)
                    }
                }
                if ($newUser.Computer) {
                    try { Set-DirectoryAssignment ([guid]$newUser.Computer) $created.DistinguishedName }
                    catch { $issues.Add('Computer: ' + $_.Exception.Message) }
                }
            }
            @{ Id = [string]$created.ObjectGUID; Issues = $issues.ToArray() }
        }
        'assign' {
            $user = Get-ADUser -Identity ([guid]$request.User) -Server $server
            Set-DirectoryAssignment ([guid]$request.Computer) $user.DistinguishedName
            @{}
        }
        'set-enabled' {
            $id = [guid]$request.User
            if ($request.Enabled) { Enable-ADAccount -Identity $id -Server $server }
            else { Disable-ADAccount -Identity $id -Server $server }
            $updated = Get-ADUser -Identity $id -Server $server
            if ([bool]$updated.Enabled -ne [bool]$request.Enabled) { throw 'The controller did not confirm the requested account state.' }
            @{}
        }
        'delete' {
            Remove-ADUser -Identity ([guid]$request.User) -Server $server -Confirm:$false
            @{}
        }
        'sync' {
            Start-DirectorySync $request.SyncServer | Out-Null
            @{}
        }
        default { throw 'Unknown directory operation.' }
    }
    ConvertTo-Json -InputObject @{ Data = $result } -Depth 8 -Compress
} catch {
    ConvertTo-Json -InputObject @{ Error = $_.Exception.Message } -Compress
}
