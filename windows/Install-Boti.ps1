#Requires -Version 5.1
#Requires -RunAsAdministrator
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [System.Net.IPAddress] $NasIp,

    [string] $InterfaceAlias = 'Ethernet'
)

$ErrorActionPreference = 'Stop'
$programFiles = [Environment]::GetFolderPath('ProgramFiles')
$python = Join-Path $programFiles 'Python311\python.exe'
$openssl = Join-Path $programFiles 'Git\usr\bin\openssl.exe'
$opensslConfig = Join-Path $programFiles 'Git\usr\ssl\openssl.cnf'
$installDir = Join-Path $programFiles 'Boti'
$truenasDir = Join-Path (Split-Path -Parent $PSScriptRoot) 'truenas'
$taskName = 'Boti Windows Agent'
$firewallName = 'BotiWindowsAgent'
$port = 47839

if (!(Test-Path -LiteralPath $python -PathType Leaf)) {
    throw "Boti wymaga Pythona 3.11 w $python."
}
if ($NasIp.AddressFamily -ne [System.Net.Sockets.AddressFamily]::InterNetwork) {
    throw 'Podaj adres IPv4 serwera TrueNAS.'
}

$adapter = Get-NetAdapter -Name $InterfaceAlias
if ($adapter.Status -ne 'Up' -or !$adapter.MacAddress) {
    throw "Podłącz kabel Ethernet i sprawdź stan karty $InterfaceAlias."
}
$addresses = @(Get-NetIPAddress -InterfaceIndex $adapter.ifIndex -AddressFamily IPv4 -AddressState Preferred)
if ($addresses.Count -ne 1 -or $addresses[0].PrefixLength -gt 30) {
    throw "Karta $InterfaceAlias musi mieć jeden adres IPv4 w sieci z adresem rozgłoszeniowym."
}
$pcIp = $addresses[0].IPAddress
$pcBytes = ([System.Net.IPAddress] $pcIp).GetAddressBytes()
$nasBytes = $NasIp.GetAddressBytes()
$networkBytes = [byte[]]::new(4)
$broadcastBytes = [byte[]]::new(4)
for ($index = 0; $index -lt 4; $index++) {
    $networkBits = [Math]::Min(8, [Math]::Max(0, $addresses[0].PrefixLength - (8 * $index)))
    $hostMask = [int] [Math]::Pow(2, 8 - $networkBits) - 1
    $networkMask = 255 - $hostMask
    if (($pcBytes[$index] -band $networkMask) -ne ($nasBytes[$index] -band $networkMask)) {
        throw 'TrueNAS i karta Ethernet w Windows muszą być w tej samej podsieci IPv4.'
    }
    $networkBytes[$index] = $pcBytes[$index] -band $networkMask
    $broadcastBytes[$index] = $pcBytes[$index] -bor $hostMask
}
$broadcast = $broadcastBytes -join '.'
$nasAddress = $NasIp.IPAddressToString
if ($nasAddress -eq $pcIp -or $nasAddress -eq $broadcast -or $nasAddress -eq ($networkBytes -join '.')) {
    throw 'Podaj adres LAN należący do serwera TrueNAS.'
}

if (!(Test-Path -LiteralPath $installDir)) {
    New-Item -ItemType Directory -Path $installDir | Out-Null
}
if ((Get-Item -LiteralPath $installDir -Force).Attributes -band [IO.FileAttributes]::ReparsePoint) {
    throw "Boti wymaga zwykłego katalogu instalacyjnego pod ścieżką $installDir."
}
$acl = New-Object System.Security.AccessControl.DirectorySecurity
$acl.SetAccessRuleProtection($true, $false)
foreach ($sidValue in @('S-1-5-18', 'S-1-5-32-544')) {
    $sid = [System.Security.Principal.SecurityIdentifier]::new($sidValue)
    $rule = [System.Security.AccessControl.FileSystemAccessRule]::new(
        $sid, 'FullControl', 'ContainerInherit, ObjectInherit', 'None', 'Allow'
    )
    $acl.AddAccessRule($rule)
}
Set-Acl -LiteralPath $installDir -AclObject $acl

$agent = Join-Path $installDir 'agent.py'
$settingsPath = Join-Path $installDir 'agent.json'
$certificate = Join-Path $installDir 'agent.crt'
$key = Join-Path $installDir 'agent.key'
$secret = $null
if (Test-Path -LiteralPath $settingsPath -PathType Leaf) {
    $secret = (Get-Content -LiteralPath $settingsPath -Raw | ConvertFrom-Json).secret
}
if ($secret -notmatch '^[A-Za-z0-9_-]{43}$') {
    $secret = & $python -I -c "import secrets; print(secrets.token_urlsafe(32))"
    if ($LASTEXITCODE -ne 0 -or $secret -notmatch '^[A-Za-z0-9_-]{43}$') {
        throw 'Generowanie klucza dostępu Boti nie powiodło się.'
    }
}

$reuseCertificate = $false
if ((Test-Path -LiteralPath $certificate) -and (Test-Path -LiteralPath $key) -and
    (Test-Path -LiteralPath $openssl)) {
    & $openssl x509 -in $certificate -noout -checkip $pcIp | Out-Null
    if ($LASTEXITCODE -eq 0) {
        & $openssl x509 -in $certificate -noout -checkend 604800 | Out-Null
        if ($LASTEXITCODE -eq 0) {
            $checkCert = 'import ssl,sys; ssl.SSLContext(ssl.PROTOCOL_TLS_SERVER).load_cert_chain(*sys.argv[1:])'
            & $python -I -c $checkCert $certificate $key
            $reuseCertificate = $LASTEXITCODE -eq 0
        }
    }
}
if (!$reuseCertificate) {
    if (!(Test-Path -LiteralPath $openssl) -or !(Test-Path -LiteralPath $opensslConfig)) {
        throw 'Do wygenerowania certyfikatu potrzebny jest Git for Windows z OpenSSL.'
    }
    $requestArgs = @(
        'req', '-config', $opensslConfig, '-x509', '-newkey', 'rsa:2048', '-noenc',
        '-days', '3650', '-subj', '/CN=Boti Windows',
        '-addext', "subjectAltName=IP:$pcIp,IP:127.0.0.1",
        '-addext', 'basicConstraints=critical,CA:FALSE',
        '-keyout', "$key.new", '-out', "$certificate.new"
    )
    & $openssl @requestArgs
    if ($LASTEXITCODE -ne 0) {
        throw 'Generowanie certyfikatu TLS Boti nie powiodło się.'
    }
    Move-Item -LiteralPath "$key.new" -Destination $key -Force
    Move-Item -LiteralPath "$certificate.new" -Destination $certificate -Force
}

$existingTask = Get-ScheduledTask -TaskPath '\' -TaskName $taskName -ErrorAction SilentlyContinue
if ($existingTask -and $existingTask.State -eq 'Running') {
    Stop-ScheduledTask -InputObject $existingTask
}
Copy-Item -LiteralPath (Join-Path $PSScriptRoot 'agent.py') -Destination $agent -Force
$settings = @{ nas_ip = $nasAddress; secret = $secret }
$settings | ConvertTo-Json | Set-Content -LiteralPath $settingsPath -Encoding UTF8

$firewall = Get-NetFirewallRule -Name $firewallName -ErrorAction SilentlyContinue
if ($firewall) {
    $firewall | Set-NetFirewallRule -RemoteAddress $nasAddress -Enabled True -Profile Any
} else {
    New-NetFirewallRule -Name $firewallName -DisplayName 'Boti Windows Agent (TrueNAS)' `
        -Direction Inbound -Action Allow -Protocol TCP -LocalPort $port -RemoteAddress $nasAddress `
        -Program $python -Profile Any | Out-Null
}

$action = New-ScheduledTaskAction -Execute $python -Argument "-I -B `"$agent`"" -WorkingDirectory $installDir
$trigger = New-ScheduledTaskTrigger -AtStartup
$taskSettings = New-ScheduledTaskSettingsSet -ExecutionTimeLimit ([TimeSpan]::Zero) `
    -StartWhenAvailable -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries `
    -RestartCount 3 -RestartInterval (New-TimeSpan -Minutes 1)
Register-ScheduledTask -TaskPath '\' -TaskName $taskName -Action $action -Trigger $trigger `
    -Settings $taskSettings -User 'SYSTEM' -RunLevel Highest -Force | Out-Null
Start-ScheduledTask -TaskPath '\' -TaskName $taskName
$ready = $false
for ($attempt = 0; $attempt -lt 20; $attempt++) {
    & $python -I -B $agent --check
    if ($LASTEXITCODE -eq 0) {
        $ready = $true
        break
    }
    Start-Sleep -Seconds 1
}
if (!$ready) {
    throw "Lokalna próba HTTPS nie powiodła się. Sprawdź zadanie $taskName i dostępność portu TCP $port."
}

$deploymentConfig = @{
    host = $pcIp
    mac = $adapter.MacAddress
    broadcast = $broadcast
    secret = $secret
    certificate = Get-Content -LiteralPath $certificate -Raw
}
$exportPath = Join-Path $truenasDir 'windows.json'
$deploymentConfig | ConvertTo-Json | Set-Content -LiteralPath $exportPath -Encoding UTF8
Write-Host "Pomocnik Boti odpowiada w Windows pod adresem ${pcIp}:$port."
Write-Host "Zapisano konfigurację TrueNAS w $exportPath."
