$ErrorActionPreference = 'Stop'
$secret = Read-Host 'Токен бота Telegram' -AsSecureString
$ptr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secret)
try {
    $info = New-Object Diagnostics.ProcessStartInfo
    $info.FileName = Join-Path $PSScriptRoot 'PrintWorks.exe'
    $info.WorkingDirectory = $PSScriptRoot
    $info.UseShellExecute = $false
    $info.EnvironmentVariables['PRINTWORKS_TELEGRAM_TOKEN'] = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($ptr)
    [void][Diagnostics.Process]::Start($info)
} finally {
    [Runtime.InteropServices.Marshal]::ZeroFreeBSTR($ptr)
    $secret.Dispose()
}
