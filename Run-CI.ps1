<#
.SYNOPSIS  Pushes this folder to a GitHub repo, runs the Windows workflow and downloads the logs (needs GitHub CLI `gh`, logged in: gh auth login).
.EXAMPLE   .\Run-CI.ps1 -Repo yourname/PCDynamicIsland          # creates the private repo if it does not exist
           Then paste ci-logs-download\ci-logs\build.log and test.log (or the failing lines) into the chat.
NOTE       Written without being able to run it (never executed). If a command fails, run the equivalent gh/git commands by hand.
#>
param([Parameter(Mandatory)][string]$Repo, [string]$Branch = 'main')
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
foreach ($t in 'git', 'gh') { if (-not (Get-Command $t -ErrorAction SilentlyContinue)) { throw "$t not found. Install it (winget install Git.Git GitHub.cli) and run: gh auth login" } }
if (-not (Test-Path .git)) { git init -b $Branch; if ($LASTEXITCODE) { throw 'git init failed' } }
if (-not (Test-Path .gitignore)) { "bin/`nobj/`nartifacts/`nci-logs/`nci-logs-download/`n.vs/`n" | Set-Content .gitignore }
git add -A; git commit -m "CI run" 2>$null | Out-Null
gh repo view $Repo 2>$null | Out-Null
if ($LASTEXITCODE -ne 0) { gh repo create $Repo --private --source . --remote origin --push; if ($LASTEXITCODE) { throw 'gh repo create failed' } }
else { if (-not (git remote | Select-String -SimpleMatch origin)) { git remote add origin "https://github.com/$Repo.git" }; git push -u origin $Branch; if ($LASTEXITCODE) { throw 'git push failed' } }
gh workflow run build-windows.yml --repo $Repo --ref $Branch
Start-Sleep -Seconds 10
$id = gh run list --repo $Repo --workflow build-windows.yml --limit 1 --json databaseId --jq '.[0].databaseId'
gh run watch $id --repo $Repo --exit-status
$code = $LASTEXITCODE
Remove-Item ci-logs-download -Recurse -Force -ErrorAction SilentlyContinue
gh run download $id --repo $Repo --dir ci-logs-download
gh run view $id --repo $Repo --log-failed | Select-Object -First 200
Write-Host "Logs downloaded to ci-logs-download\ (ci-logs\build.log, test.log, installer.log, msix.log). Run exit code: $code"
exit $code
