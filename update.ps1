# Updates this repo from the newest XIVChatHub-source zip in your Downloads folder,
# deletes all the downloaded copies, then commits and pushes (which triggers a new release).
#
# Usage (from anywhere):
#   powershell -ExecutionPolicy Bypass -File D:\Dev\XIVChatHub\update.ps1 "What changed"
#
# The message is optional.

param(
    [string]$Message = "Update XIVChatHub"
)

$ErrorActionPreference = 'Stop'

$repo      = $PSScriptRoot                      # e.g. D:\Dev\XIVChatHub
$parent    = Split-Path $repo -Parent           # e.g. D:\Dev  (the zip contains an XIVChatHub folder)
$downloads = Join-Path $HOME 'Downloads'
$pattern   = 'XIVChatHub-source*.zip'           # matches "XIVChatHub-source.zip", "... (1).zip", "... (2).zip"…

# Newest download wins.
$zips = @(Get-ChildItem -LiteralPath $downloads -Filter $pattern -File | Sort-Object LastWriteTime -Descending)
if ($zips.Count -eq 0) {
    Write-Host "No $pattern found in $downloads." -ForegroundColor Red
    exit 1
}
$zip = $zips[0]
Write-Host "Using $($zip.Name)  (downloaded $($zip.LastWriteTime))" -ForegroundColor Cyan

# Extract over the repo (the zip's top folder is XIVChatHub, so extract into its parent).
Expand-Archive -LiteralPath $zip.FullName -DestinationPath $parent -Force
Write-Host "Extracted into $repo" -ForegroundColor Green

# Clean up every downloaded copy so the next one has the plain name again.
$zips | Remove-Item -Force
Write-Host "Deleted $($zips.Count) zip file(s) from Downloads" -ForegroundColor Green

# Commit and push.
Set-Location -LiteralPath $repo
git add -A
$changes = git status --porcelain
if (-not $changes) {
    Write-Host "Nothing changed, so nothing to commit." -ForegroundColor Yellow
    exit 0
}
git status --short
git commit -m $Message
git push
Write-Host "Pushed. GitHub will build and publish the new release." -ForegroundColor Green
