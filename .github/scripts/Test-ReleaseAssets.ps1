<#
.SYNOPSIS
  Validates a CharacterRuntime.NET release asset directory and returns the NuGet publication order.

.DESCRIPTION
  Used by release.yml (after packing, before the GitHub Release is created) and by publish-nuget.yml (on the assets downloaded
  from the GitHub Release, before NuGet authentication). The directory must contain exactly:
    - one .nupkg and one .snupkg for each SDK package of the inventory below, versioned <Version>;
    - with -Players: CharacterPlayer.Wpf-<Version>-win-x64.zip and CharacterPlayer.Blazor-<Version>-web.zip;
    - with -Checksums: SHA256SUMS.txt listing every other file exactly once with its SHA-256.
  Every package's nuspec is checked (identity, version, license, icon, README, repository, SDK dependency versions), every symbol
  package's identity and portable PDBs, and the players' required files. Any failure throws.

  The output is the package IDs in publication order, derived from the dependency graph of the nuspecs (dependencies first).
#>
param(
  [Parameter(Mandatory)][string]$Directory,
  [Parameter(Mandatory)][string]$Version,
  [switch]$Players,
  [switch]$Checksums
)

$ErrorActionPreference = 'Stop'
Set-StrictMode -Version Latest
Add-Type -AssemblyName System.IO.Compression, System.IO.Compression.FileSystem

# The public SDK packages. Adding or removing a package ID is a deliberate change of this list.
$inventory = @(
  'CharacterRuntime.Acs', 'CharacterRuntime.Core', 'CharacterRuntime.Wpf', 'CharacterRuntime.Blazor',
  'CharacterRuntime.Script', 'CharacterRuntime.Pack', 'CharacterRuntime.ScriptPack'
)
$repositoryUrl = 'https://github.com/lubomirklimes/CharacterRuntime.NET'
$semver = '^(0|[1-9]\d*)\.(0|[1-9]\d*)\.(0|[1-9]\d*)(-[0-9A-Za-z-]+(\.[0-9A-Za-z-]+)*)?$'

function Fail([string]$message) { throw "Release asset validation failed: $message" }

if ($Version -cnotmatch $semver) { Fail "'$Version' is not a release version (<major>.<minor>.<patch>[-<prerelease>])." }
if (-not (Test-Path $Directory -PathType Container)) { Fail "directory '$Directory' does not exist." }
$Directory = (Resolve-Path $Directory).Path

# Exact file inventory.
$expected = [Collections.Generic.List[string]]::new()
foreach ($id in $inventory) { $expected.Add("$id.$Version.nupkg"); $expected.Add("$id.$Version.snupkg") }
if ($Players) {
  $expected.Add("CharacterPlayer.Wpf-$Version-win-x64.zip")
  $expected.Add("CharacterPlayer.Blazor-$Version-web.zip")
}
if ($Checksums) { $expected.Add('SHA256SUMS.txt') }
$actual = @(Get-ChildItem -LiteralPath $Directory -Force | ForEach-Object Name)
$missing = @($expected | Where-Object { $_ -cnotin $actual })
$unexpected = @($actual | Where-Object { $_ -cnotin $expected })
if ($missing) { Fail "missing: $($missing -join ', ')" }
if ($unexpected) { Fail "unexpected: $($unexpected -join ', ')" }
Get-ChildItem -LiteralPath $Directory -Force | Where-Object { $_.PSIsContainer -or $_.Length -eq 0 } |
  ForEach-Object { Fail "$($_.Name) is a directory or empty." }

# Checksums: every other file exactly once, lower-case hex, two spaces, file name.
if ($Checksums) {
  $listed = @{}
  foreach ($line in [IO.File]::ReadAllLines((Join-Path $Directory 'SHA256SUMS.txt'))) {
    if ($line -eq '') { continue }
    if ($line -cnotmatch '^([0-9a-f]{64})  (\S+)$') { Fail "malformed SHA256SUMS.txt line '$line'." }
    if ($listed.ContainsKey($Matches[2])) { Fail "SHA256SUMS.txt lists $($Matches[2]) twice." }
    $listed[$Matches[2]] = $Matches[1]
  }
  foreach ($name in $expected | Where-Object { $_ -ne 'SHA256SUMS.txt' }) {
    if (-not $listed.ContainsKey($name)) { Fail "SHA256SUMS.txt does not list $name." }
    $hash = (Get-FileHash -LiteralPath (Join-Path $Directory $name) -Algorithm SHA256).Hash.ToLowerInvariant()
    if ($hash -cne $listed[$name]) { Fail "checksum mismatch: $name." }
    $listed.Remove($name)
  }
  if ($listed.Count) { Fail "SHA256SUMS.txt lists unknown files: $($listed.Keys -join ', ')" }
}

function Read-Zip([string]$path) {
  $zip = [IO.Compression.ZipFile]::OpenRead($path)
  try {
    $entries = @($zip.Entries | ForEach-Object FullName)
    $nuspecEntry = $zip.Entries | Where-Object { $_.FullName -notmatch '/' -and $_.Name -like '*.nuspec' }
    $nuspec = $null
    if (@($nuspecEntry).Count -eq 1) {
      $reader = [IO.StreamReader]::new($nuspecEntry.Open())
      try { [xml]$nuspec = $reader.ReadToEnd() } finally { $reader.Dispose() }
    }
    $pdbs = @{}
    foreach ($e in $zip.Entries | Where-Object { $_.Name -like '*.pdb' }) {
      $s = $e.Open(); $buffer = [byte[]]::new(4)
      try { $read = $s.Read($buffer, 0, 4) } finally { $s.Dispose() }
      $pdbs[$e.FullName] = ($read -eq 4 -and [Text.Encoding]::ASCII.GetString($buffer) -eq 'BSJB')
    }
    [pscustomobject]@{ Entries = $entries; Nuspec = $nuspec; Pdbs = $pdbs }
  } finally { $zip.Dispose() }
}

# Packages.
$dependencies = @{}
foreach ($id in $inventory) {
  $name = "$id.$Version.nupkg"
  $package = Read-Zip (Join-Path $Directory $name)
  if (-not $package.Nuspec) { Fail "$name has no single root nuspec." }
  $m = $package.Nuspec.package.metadata
  if ($m.id -cne $id) { Fail "$name contains package ID '$($m.id)'." }
  if ($m.version -cne $Version) { Fail "$name contains version '$($m.version)'." }
  if ([string]::IsNullOrWhiteSpace($m.description)) { Fail "$name has no description." }
  if ([string]::IsNullOrWhiteSpace($m.authors)) { Fail "$name has no authors." }
  if (-not $m.license -or $m.license.type -ne 'expression' -or $m.license.InnerText -cne 'MIT') { Fail "$name does not declare the MIT license expression." }
  if ($m.icon -cne 'CharacterRuntime.png' -or 'CharacterRuntime.png' -cnotin $package.Entries) { Fail "$name lacks the package icon." }
  if ($m.readme -cne 'NuGet.README.md' -or 'NuGet.README.md' -cnotin $package.Entries) { Fail "$name lacks the package README." }
  if ($m.projectUrl -cne $repositoryUrl) { Fail "$name has project URL '$($m.projectUrl)'." }
  if (-not $m.repository -or $m.repository.type -cne 'git' -or $m.repository.url -cne $repositoryUrl -or $m.repository.commit -cnotmatch '^[0-9a-f]{40}$') {
    Fail "$name lacks the git repository URL and commit (Source Link)."
  }
  $assemblies = @($package.Entries | Where-Object { $_ -match '^lib/[^/]+/[^/]+\.dll$' })
  if (-not $assemblies -or ($assemblies | Where-Object { $_ -notmatch "/$([regex]::Escape($id))\.dll$" })) {
    Fail "$name contains unexpected assemblies: $($assemblies -join ', ')"
  }
  $forbidden = @($package.Entries | Where-Object { $_ -match '(?i)\.pdb$|tests?\.dll$|xunit|\.(acs|acf|charpack|nupkg|snupkg)$|(^|/)(bin|obj)/' })
  if ($forbidden) { Fail "$name contains unintended files: $($forbidden -join ', ')" }
  $deps = @()
  foreach ($d in @($package.Nuspec.SelectNodes("//*[local-name()='dependency']"))) {
    if ($d.id -notlike 'CharacterRuntime.*') { continue }
    if ($d.id -cnotin $inventory) { Fail "$name depends on unknown SDK package '$($d.id)'." }
    if ($d.version -cne $Version -and $d.version -cne "[$Version]") { Fail "$name depends on $($d.id) '$($d.version)', not $Version." }
    $deps += $d.id
  }
  $dependencies[$id] = @($deps | Sort-Object -Unique)

  $symbols = "$id.$Version.snupkg"
  $snupkg = Read-Zip (Join-Path $Directory $symbols)
  if (-not $snupkg.Nuspec) { Fail "$symbols has no single root nuspec." }
  $sm = $snupkg.Nuspec.package.metadata
  if ($sm.id -cne $id -or $sm.version -cne $Version) { Fail "$symbols contains $($sm.id) $($sm.version)." }
  if (@($snupkg.Nuspec.SelectNodes("//*[local-name()='packageType' and @name='SymbolsPackage']")).Count -ne 1) { Fail "$symbols is not a symbol package." }
  foreach ($assembly in $assemblies) {
    $pdb = [IO.Path]::ChangeExtension($assembly, '.pdb')
    if (-not $snupkg.Pdbs.ContainsKey($pdb)) { Fail "$symbols lacks $pdb." }
    if (-not $snupkg.Pdbs[$pdb]) { Fail "$symbols contains a non-portable $pdb." }
  }
  Write-Host "ok  $name ($(($assemblies | ForEach-Object { $_.Split('/')[1] }) -join ', ')); depends on: $(if ($dependencies[$id]) { $dependencies[$id] -join ', ' } else { '-' })"
}

# Players.
if ($Players) {
  # Required entries as anchored patterns (the Blazor site's framework files carry content fingerprints).
  $modules = 'Acs', 'Core', 'Script', 'Pack', 'ScriptPack'
  $playerFiles = @{
    "CharacterPlayer.Wpf-$Version-win-x64.zip" = @('CharacterPlayer\.Wpf\.exe', 'CharacterPlayer\.Wpf\.dll', 'LICENSE', 'THIRD-PARTY-NOTICES\.md',
      'System\.Speech\.dll', 'CharacterRuntime\.Wpf\.dll') + ($modules | ForEach-Object { "CharacterRuntime\.$_\.dll" })
    "CharacterPlayer.Blazor-$Version-web.zip" = @('index\.html', 'LICENSE', 'THIRD-PARTY-NOTICES\.md', '_framework/blazor\.webassembly(\.[0-9a-z]+)?\.js',
      '_content/CharacterRuntime\.Blazor/characterRuntime\.js', '_framework/CharacterPlayer\.Blazor(\.[0-9a-z]+)?\.wasm',
      '_framework/CharacterRuntime\.Blazor(\.[0-9a-z]+)?\.wasm') + ($modules | ForEach-Object { "_framework/CharacterRuntime\.$_(\.[0-9a-z]+)?\.wasm" })
  }
  foreach ($zipName in $playerFiles.Keys) {
    $content = Read-Zip (Join-Path $Directory $zipName)
    $entries = @($content.Entries | ForEach-Object { $_.Replace('\', '/') })
    $absent = @($playerFiles[$zipName] | Where-Object { $pattern = "^$_$"; -not ($entries | Where-Object { $_ -cmatch $pattern }) })
    if ($absent) { Fail "$zipName lacks $($absent -join ', ')" }
    $forbidden = @($entries | Where-Object { $_ -match '(?i)\.pdb$|\.(acs|acf|charpack|nupkg)$|appsettings\.Development\.json$' })
    if ($forbidden) { Fail "$zipName contains unintended files: $($forbidden -join ', ')" }
    Write-Host "ok  $zipName ($($entries.Count) entries)"
  }
}

# Publication order: dependencies first; ties keep the inventory order.
$order = [Collections.Generic.List[string]]::new()
while ($order.Count -lt $inventory.Count) {
  $next = $inventory | Where-Object { $_ -notin $order -and -not ($dependencies[$_] | Where-Object { $_ -notin $order }) } | Select-Object -First 1
  if (-not $next) { Fail 'the SDK package dependencies contain a cycle.' }
  $order.Add($next)
}
Write-Host "Publication order: $($order -join ' -> ')"
$order
