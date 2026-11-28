# Only for a disposable GitHub-hosted Windows runner, never a user's Office installation.
$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true' -or $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
    throw 'Access Runtime installation is restricted to GitHub-hosted runners.'
}
if (-not [Environment]::Is64BitProcess) { throw '64-bit Windows PowerShell is required.' }

$work = Join-Path $env:RUNNER_TEMP 'AL-access-runtime'
New-Item -ItemType Directory -Path $work -Force | Out-Null
# Microsoft updates the ODT filename. Discover it on the official download page.
$page = Invoke-WebRequest 'https://www.microsoft.com/en-us/download/details.aspx?id=49117' -UseBasicParsing
$urls = @([regex]::Matches($page.Content, 'https://download\.microsoft\.com/[^"<>\s]+/officedeploymenttool_[^"<>\s]+\.exe') |
    ForEach-Object { $_.Value } | Sort-Object -Unique)
if ($urls.Count -ne 1) { throw 'Cannot identify the Office Deployment Tool download on the Microsoft page.' }
$installer = Join-Path $work 'odt.exe'
Invoke-WebRequest $urls[0] -OutFile $installer -UseBasicParsing
$signature = Get-AuthenticodeSignature -LiteralPath $installer
if ($signature.Status -ne 'Valid' -or $signature.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation,') {
    throw 'Office Deployment Tool must have a valid Microsoft signature.'
}
$extract = Start-Process -FilePath $installer -ArgumentList "/quiet /extract:`"$work`"" -WindowStyle Hidden -Wait -PassThru
if ($extract.ExitCode -ne 0) { throw "ODT extraction failed: $($extract.ExitCode)" }
$config = Join-Path $work 'access-runtime.xml'
@'
<Configuration>
  <Add OfficeClientEdition="64" Channel="Current">
    <Product ID="AccessRuntimeRetail"><Language ID="en-us" /></Product>
  </Add>
  <Display Level="None" AcceptEULA="TRUE" />
  <Updates Enabled="FALSE" />
</Configuration>
'@ | Set-Content -LiteralPath $config -Encoding UTF8
$install = Start-Process -FilePath (Join-Path $work 'setup.exe') -ArgumentList "/configure `"$config`"" -WindowStyle Hidden -Wait -PassThru
if ($install.ExitCode -notin 0, 3010) { throw "Access Runtime installation failed: $($install.ExitCode)" }
# Verify the exact provider used by AL against a temporary copy of the seed.
Add-Type -AssemblyName System.Data
$database = Join-Path $work 'base.accdb'
Copy-Item -LiteralPath (Join-Path (Split-Path $PSScriptRoot -Parent) 'base.accdb') -Destination $database
$connection = New-Object System.Data.OleDb.OleDbConnection "Provider=Microsoft.ACE.OLEDB.12.0;Data Source=$database;Mode=Read;OLE DB Services=-4"
try { $connection.Open(); Write-Host 'ACE x64 is available.' }
finally { $connection.Dispose() }
