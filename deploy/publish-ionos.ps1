# Publie Enterprise Agent Platform sur le serveur Debian (IONOS) préparé par deploy/debian/install-eap.sh.
# Compile une version autonome linux-x64 (aucun runtime .NET à installer sur le serveur), y joint les fiches agents,
# l'envoie par SSH et l'active avec « eap-deploy » (contrôle de /health, retour arrière automatique en cas d'échec).
#
# Usage : .\deploy\publish-ionos.ps1 [-Server utilisateur@serveur]
# Sans -Server, la cible est lue dans la variable d'environnement EAP_DEPLOY_SERVER (l'adresse ne figure pas dans le dépôt).
param([string]$Server = $env:EAP_DEPLOY_SERVER)
$ErrorActionPreference = "Stop"
if (-not $Server) { throw "Cible absente : passez -Server utilisateur@serveur ou définissez EAP_DEPLOY_SERVER." }
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path ([IO.Path]::GetTempPath()) "eap-publish"
$archive = Join-Path ([IO.Path]::GetTempPath()) "eap-release.tar.gz"

Remove-Item -Recurse -Force $out -ErrorAction SilentlyContinue
try {
dotnet test (Join-Path $root "EnterpriseAgentPlatform.slnx")
if ($LASTEXITCODE -ne 0) { throw "Tests en échec : publication annulée." }
dotnet publish (Join-Path $root "src/Eap.Api/Eap.Api.csproj") -c Release -r linux-x64 --self-contained -o $out
if ($LASTEXITCODE -ne 0) { throw "Échec de la compilation." }
Copy-Item -Recurse (Join-Path $root "agents") (Join-Path $out "agents")

tar -czf $archive -C $out .
scp $archive "${Server}:/tmp/eap-release.tar.gz"
ssh $Server "sudo eap-deploy /tmp/eap-release.tar.gz && rm -f /tmp/eap-release.tar.gz"
if ($LASTEXITCODE -ne 0) { throw "Échec du déploiement : la version précédente a été remise en service." }
}
finally {
    # La version compilée pèse plus de 100 Mo : on ne la laisse pas dans le dossier temporaire.
    Remove-Item -Recurse -Force $out, $archive -ErrorAction SilentlyContinue
}
