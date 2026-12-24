<#
.SYNOPSIS
  Restore, format-check, build and test the solution. CI calls exactly this script.
.PARAMETER Configuration
  Release (default) or Debug.
.PARAMETER SkipTests
  Skip the test step.
.PARAMETER Sign
  Sign every EveryApp.*.dll, Ferry.*.dll, ferry.exe, Ferry.App.exe and Ferry.Helper.exe in artifacts/ and verify each signature is Valid.
  Certificate: EVERYAPP_SIGN_THUMBPRINT (local, cert in CurrentUser\My) or EVERYAPP_SIGN_PFX_BASE64 +
  EVERYAPP_SIGN_PFX_PASSWORD (CI). In CI the public certificate is also added to LocalMachine\Root for the
  duration of the signing step (ephemeral runner only) so the strict Valid check can pass; it is removed afterwards.
.PARAMETER SignOnly
  Implies -Sign. Skips restore, format, build and test and only signs files already present in artifacts/.
  Lets a release workflow keep the signing secrets out of every build and test step.
#>
[CmdletBinding()]
param(
    [ValidateSet('Release', 'Debug')]
    [string]$Configuration = 'Release',
    [switch]$SkipTests,
    [switch]$Sign,
    [switch]$SignOnly
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = $PSScriptRoot
$solution = Join-Path $root 'EveryApp.slnx'

function Invoke-Step {
    param([string]$Name, [scriptblock]$Command)
    Write-Host "==> $Name" -ForegroundColor Cyan
    & $Command
    if ($LASTEXITCODE -ne 0) {
        throw "Step '$Name' failed with exit code $LASTEXITCODE."
    }
}

function Find-SignTool {
    $kits = Join-Path ${env:ProgramFiles(x86)} 'Windows Kits\10\bin'
    $found = Get-ChildItem -Path $kits -Directory -ErrorAction SilentlyContinue |
        Where-Object { $_.Name -match '^\d+\.\d+\.\d+\.\d+$' } |
        Sort-Object { [version]$_.Name } -Descending |
        ForEach-Object { Join-Path $_.FullName 'x64\signtool.exe' } |
        Where-Object { Test-Path -LiteralPath $_ } |
        Select-Object -First 1
    if (-not $found) {
        $cmd = Get-Command signtool.exe -ErrorAction SilentlyContinue | Select-Object -First 1
        if ($cmd) { $found = $cmd.Source }
    }
    if (-not $found) {
        throw 'signtool.exe not found. Install the Windows SDK (Signing Tools for Desktop Apps) and retry.'
    }
    return $found
}

function Invoke-Signing {
    param([string]$ArtifactsRoot, [string]$Configuration)

    $signtool = Find-SignTool
    $importedThumbprint = $null
    $pfxFile = $null
    $cerFile = $null
    $rootThumbprint = $null
    try {
        if ($env:EVERYAPP_SIGN_PFX_BASE64) {
            # CI: decode the PFX to the runner's temp folder and import it for this user only.
            if (-not $env:EVERYAPP_SIGN_PFX_PASSWORD) { throw 'EVERYAPP_SIGN_PFX_PASSWORD is not set.' }
            $tempRoot = if ($env:RUNNER_TEMP) { $env:RUNNER_TEMP } else { [IO.Path]::GetTempPath() }
            $pfxFile = Join-Path $tempRoot ('everyapp-' + [guid]::NewGuid().ToString('N') + '.pfx')
            [IO.File]::WriteAllBytes($pfxFile, [Convert]::FromBase64String($env:EVERYAPP_SIGN_PFX_BASE64))
            $securePassword = ConvertTo-SecureString -String $env:EVERYAPP_SIGN_PFX_PASSWORD -AsPlainText -Force
            $imported = Import-PfxCertificate -FilePath $pfxFile -CertStoreLocation Cert:\CurrentUser\My -Password $securePassword
            $thumbprint = $imported.Thumbprint
            $importedThumbprint = $thumbprint

            # Ephemeral CI runner only: trust the public part so the Valid check can pass, removed in finally.
            if ($env:CI -ne 'true' -or -not $env:GITHUB_ACTIONS) {
                throw 'Refusing to trust a certificate machine-wide outside CI. Use EVERYAPP_SIGN_THUMBPRINT locally.'
            }
            $cerFile = Join-Path $tempRoot ('everyapp-' + [guid]::NewGuid().ToString('N') + '.cer')
            [void](Export-Certificate -Cert $imported -FilePath $cerFile)
            # Set before the import so a failure part-way through still removes it in finally.
            $rootThumbprint = $thumbprint
            [void](Import-Certificate -FilePath $cerFile -CertStoreLocation Cert:\LocalMachine\Root)
        }
        elseif ($env:EVERYAPP_SIGN_THUMBPRINT) {
            $thumbprint = $env:EVERYAPP_SIGN_THUMBPRINT -replace '\s', ''
        }
        else {
            throw 'No signing certificate configured. Set EVERYAPP_SIGN_THUMBPRINT (local) or EVERYAPP_SIGN_PFX_BASE64 and EVERYAPP_SIGN_PFX_PASSWORD (CI).'
        }

        if ($thumbprint -notmatch '^[0-9A-Fa-f]{40}$') { throw 'The signing thumbprint is not a valid SHA-1 thumbprint.' }

        # Binaries we ship: our own assemblies, the CLI, the copy window and the tray helper. Test projects and the bench tool are never signed.
        $files = @(Get-ChildItem -Path $ArtifactsRoot -Recurse -File -ErrorAction SilentlyContinue |
                Where-Object {
                    ($_.FullName -match ('[\\/]bin[\\/][^\\/]+[\\/]' + $Configuration.ToLowerInvariant() + '_') -or
                    $_.FullName -match '[\\/]publish[\\/]') -and
                    $_.FullName -notmatch '\.Tests[\\/]' -and
                    $_.FullName -notmatch '[\\/]Ferry\.Bench[\\/]' -and
                    $_.FullName -notmatch '[\\/]Ferry\.Handoff\.TestChild[\\/]' -and
                    ($_.Name -like 'EveryApp.*.dll' -or $_.Name -like 'Ferry.*.dll' -or $_.Name -ieq 'ferry.dll' -or $_.Name -in 'ferry.exe', 'Ferry.App.exe', 'Ferry.Helper.exe')
                })
        if ($files.Count -eq 0) { throw "No binaries to sign under $ArtifactsRoot. Build first." }

        # A program added to the release folder but not to the list above must stop the release, not ship unsigned.
        $signedPaths = @($files | ForEach-Object { $_.FullName })
        $unlisted = @(Get-ChildItem -Path (Join-Path $ArtifactsRoot 'publish/ferry') -Recurse -File -Filter '*.exe' -ErrorAction SilentlyContinue |
                Where-Object { $_.FullName -notin $signedPaths })
        if ($unlisted) { throw ('These programs would ship unsigned: ' + (($unlisted | ForEach-Object { $_.Name }) -join ', ')) }

        foreach ($file in $files) {
            Write-Host "==> sign $($file.Name)" -ForegroundColor Cyan
            & $signtool sign /fd SHA256 /td SHA256 /tr http://timestamp.digicert.com /sha1 $thumbprint $file.FullName
            if ($LASTEXITCODE -ne 0) {
                # One retry: the timestamp server is a network service.
                Start-Sleep -Seconds 5
                & $signtool sign /fd SHA256 /td SHA256 /tr http://timestamp.digicert.com /sha1 $thumbprint $file.FullName
                if ($LASTEXITCODE -ne 0) { throw "signtool failed for $($file.Name) (exit code $LASTEXITCODE)." }
            }
        }

        $bad = @()
        foreach ($file in $files) {
            $sig = Get-AuthenticodeSignature -LiteralPath $file.FullName
            if ($sig.Status -ne 'Valid') { $bad += "$($file.Name): $($sig.Status)" }
        }
        if ($bad) { throw ('Signature check failed (every file must be Valid): ' + ($bad -join '; ')) }
        Write-Host "Signed and verified $($files.Count) file(s)." -ForegroundColor Green
    }
    finally {
        if ($importedThumbprint) {
            Remove-Item -Path "Cert:\CurrentUser\My\$importedThumbprint" -DeleteKey -Force -ErrorAction SilentlyContinue
        }
        if ($rootThumbprint) {
            Remove-Item -Path "Cert:\LocalMachine\Root\$rootThumbprint" -Force -ErrorAction SilentlyContinue
        }
        if ($cerFile) {
            Remove-Item -LiteralPath $cerFile -Force -ErrorAction SilentlyContinue
        }
        if ($pfxFile) {
            Remove-Item -LiteralPath $pfxFile -Force -ErrorAction SilentlyContinue
        }
    }
}

Push-Location $root
try {
    if (-not $SignOnly) {
        # The solution lists every project, so no folder walk is needed.
        $projects = @(([xml](Get-Content -LiteralPath $solution -Raw)).SelectNodes('//Project') |
                ForEach-Object { Join-Path $root $_.Path })
        if ($projects.Count -eq 0) { throw "No projects found in $solution." }
        $missing = @($projects | Where-Object { -not (Test-Path -LiteralPath (Join-Path (Split-Path -Parent $_) 'packages.lock.json')) })

        if ($missing.Count -eq 0) {
            Invoke-Step 'restore (locked)' { dotnet restore $solution --locked-mode }
        }
        elseif ($env:CI) {
            throw ('Missing packages.lock.json in CI for: ' + (($missing | ForEach-Object { Split-Path -Leaf $_ }) -join ', ') + '. Generate them locally with ./build.ps1 and commit them.')
        }
        else {
            Write-Host 'Some lock files are missing: generating them (commit the result).' -ForegroundColor Yellow
            Invoke-Step 'restore (generate lock files)' { dotnet restore $solution }
        }

        Invoke-Step 'format check' { dotnet format $solution --verify-no-changes --no-restore }
        Invoke-Step 'build' { dotnet build $solution -c $Configuration --no-restore }

        # The tray helper is Native AOT: publishing it proves it stays AOT-safe. Any trim/AOT warning fails the build (warnings are errors).
        # Native AOT's linker step runs vswhere; make sure the Visual Studio Installer folder is on PATH for this process only.
        if (-not (Get-Command vswhere.exe -ErrorAction SilentlyContinue)) {
            $installer = Join-Path ${env:ProgramFiles(x86)} 'Microsoft Visual Studio\Installer'
            if (Test-Path -LiteralPath $installer) { $env:PATH = $env:PATH + ';' + $installer }
        }
        Invoke-Step 'publish Ferry.Helper (Native AOT)' { dotnet publish (Join-Path $root 'src/Ferry.Helper') -c $Configuration -r win-x64 --self-contained --no-restore -warnaserror }

        if (-not $SkipTests) {
            $principal = [Security.Principal.WindowsPrincipal]::new([Security.Principal.WindowsIdentity]::GetCurrent())
            $elevated = $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
            if ($elevated -and $env:GITHUB_ACTIONS -ne 'true') {
                throw 'Run build.ps1 from a normal (non-administrator) window: the Ferry CLI tests check that Ferry refuses administrator rights.'
            }

            if ($elevated -and $env:RUNNER_ENVIRONMENT -ne 'github-hosted') {
                throw 'This runner runs as administrator but is not a GitHub-hosted runner. The Ferry CLI tests need a normal (non-administrator) account: run the job as one.'
            }

            if ($elevated) {
                # GitHub's Windows runner account is an administrator, and Ferry refuses to copy with administrator
                # rights. Run every other test project as the runner account, and the CLI tests as a temporary
                # standard user so they exercise Ferry exactly as a normal user would.
                $testFilter = @('--filter-not-trait', 'Category=Machine')
                $cliProject = Join-Path $root 'tests/Ferry.Cli.Tests/Ferry.Cli.Tests.csproj'
                $testProjects = Get-ChildItem -Path (Join-Path $root 'tests') -Recurse -Filter '*.Tests.csproj' |
                    Where-Object { $_.FullName -ne (Resolve-Path -LiteralPath $cliProject).Path }
                foreach ($project in $testProjects) {
                    Invoke-Step "test $($project.BaseName) (CI: skipping Category=Machine)" { dotnet test --project $project.FullName -c $Configuration --no-build -- @testFilter }
                }

                # The test program is run directly (xUnit's own runner options), because `dotnet test` would need the
                # runner account's SDK and package folders. The TRX file proves the tests really ran.
                $cliOutput = Join-Path $root ('artifacts/bin/Ferry.Cli.Tests/' + $Configuration.ToLowerInvariant() + '_win-x64')
                $cliTrx = Join-Path $cliOutput 'TestResults/cli-standard-user.trx'
                [void](New-Item -ItemType Directory -Force -Path (Split-Path $cliTrx))
                Remove-Item -LiteralPath $cliTrx -Force -ErrorAction SilentlyContinue
                $cliExe = Join-Path $cliOutput 'Ferry.Cli.Tests.exe'
                $cliFilter = @('-trait-', 'Category=Machine', '-noColor')

                # List the test methods first (discovery only, nothing runs), so every one of them must show up as passed.
                $cliMethods = @(& $cliExe -list tests @cliFilter | Where-Object { $_ -like 'Ferry.Cli.Tests.*' } | ForEach-Object { $_.Trim() })
                if ($LASTEXITCODE -ne 0) { throw "Listing the Ferry CLI tests failed with exit code $LASTEXITCODE." }

                Invoke-Step 'test Ferry.Cli.Tests (CI: as a temporary standard user)' {
                    & (Join-Path $root 'scripts/Invoke-AsStandardUser.ps1') -FilePath $cliExe `
                        -ArgumentList ($cliFilter + @('-result-trx', $cliTrx)) -WritableFolder $cliOutput -TimeoutMinutes 10
                }

                # A floor near today's count catches a filter that silently drops most tests (xUnit exits 0 when none run).
                $minimumCliTests = 35
                if (-not (Test-Path -LiteralPath $cliTrx)) { throw 'Ferry.Cli.Tests wrote no results file.' }
                $trx = [xml](Get-Content -LiteralPath $cliTrx -Raw)
                $counters = $trx.TestRun.ResultSummary.Counters
                if ([int]$counters.total -lt $minimumCliTests -or [int]$counters.failed -ne 0 -or [int]$counters.notExecuted -ne 0) {
                    throw "Ferry.Cli.Tests: $($counters.total) test(s) (at least $minimumCliTests expected), $($counters.failed) failed, $($counters.notExecuted) not run."
                }
                $passedNames = @($trx.TestRun.Results.UnitTestResult | Where-Object { $_.outcome -eq 'Passed' } | ForEach-Object { $_.testName })
                $missing = @($cliMethods | Where-Object { $m = $_; -not ($passedNames | Where-Object { $_ -eq $m -or $_.StartsWith($m + '(') }) })
                if ($cliMethods.Count -lt 1 -or $missing.Count -gt 0) {
                    throw ('Ferry.Cli.Tests: these tests did not pass or did not run: ' + ($missing -join ', '))
                }
                Write-Host "Ferry.Cli.Tests: $($counters.passed) of $($counters.total) passed; all $($cliMethods.Count) test methods ran." -ForegroundColor Green
            }
            elseif ($env:CI) {
                # Category=Machine tests inspect this PC's real drives (device resolver), so they only make sense locally.
                Invoke-Step 'test (CI: skipping Category=Machine)' { dotnet test --solution $solution -c $Configuration --no-build -- --filter-not-trait 'Category=Machine' }
            }
            else {
                Invoke-Step 'test' { dotnet test --solution $solution -c $Configuration --no-build }
            }
        }
    }

    if ($Sign -or $SignOnly) {
        Invoke-Signing -ArtifactsRoot (Join-Path $root 'artifacts') -Configuration $Configuration
    }

    Write-Host 'Build OK.' -ForegroundColor Green
}
finally {
    Pop-Location
}
