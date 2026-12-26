# Publie la version inscrite dans VERSION : les widgets installés la récupèrent tout seuls.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
$version = (Get-Content VERSION -TotalCount 1).Trim()
if ($version -notmatch '^\d+\.\d+\.\d+$') { throw "VERSION doit avoir la forme 1.2.3 (lu : $version)" }
if (git tag --list "v$version") { throw "La version $version existe déjà : change le numéro dans VERSION." }

powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
if ($LASTEXITCODE -ne 0) { throw 'Compilation en échec' }

git add -A
git commit -m "Version $version"
git push origin main
if ($LASTEXITCODE -ne 0) { throw 'Envoi en échec' }
gh release create "v$version" dist/battry-setup.exe --title "battry $version" --notes "Télécharger **battry-setup.exe** et le lancer. Les versions 1.1.0 et suivantes se mettent à jour toutes seules."
if ($LASTEXITCODE -ne 0) { throw 'Création de la release en échec' }
git fetch --tags
