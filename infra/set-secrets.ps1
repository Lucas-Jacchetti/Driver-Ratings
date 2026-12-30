# Grava os segredos da API no SSM Parameter Store (criptografados).
# Rode uma vez, antes do primeiro deploy. Nada e mostrado na tela.
# Para trocar so a conexao depois, sem deslogar ninguem: .\set-secrets.ps1 -KeepJwtSecret
param([switch]$KeepJwtSecret)

$ErrorActionPreference = 'Stop'
$region = 'us-east-2'
$prefix = '/driver-ratings/prod'

function Set-SecretParameter([string]$Name, [string]$Value) {
    aws ssm put-parameter --region $region --name "$prefix/$Name" --type SecureString --overwrite --value $Value | Out-Null
    if ($LASTEXITCODE -ne 0) { throw "Falha ao gravar $prefix/$Name" }
    Write-Host "OK: $prefix/$Name"
}

$secure = Read-Host 'Connection string do Neon de producao (formato Npgsql: Host=...;Database=...)' -AsSecureString
$connectionString = [System.Net.NetworkCredential]::new('', $secure).Password
if ($connectionString -notmatch 'Host=') { throw 'Use o formato Npgsql (Host=...;Username=...), nao postgresql://' }
Set-SecretParameter 'ConnectionStrings/DefaultConnection' $connectionString

if (-not $KeepJwtSecret) {
    $bytes = New-Object byte[] 48
    $rng = [System.Security.Cryptography.RandomNumberGenerator]::Create()
    $rng.GetBytes($bytes)
    $rng.Dispose()
    Set-SecretParameter 'Jwt/Secret' ([Convert]::ToBase64String($bytes))
}
