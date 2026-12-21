#!/usr/bin/env bash
set -euo pipefail
root=$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)
cd "$root"
output="$root/dist"
mkdir -p "$output"
publish="$output/win-x64"
staging=$(mktemp -d "$output/.publish.XXXXXX")
trap 'rm -rf -- "$staging"' EXIT
: "${MGFXC_WINE_PATH:=$HOME/.winemonogame}"
export MGFXC_WINE_PATH
# Build a complete Windows distribution. The signing script runs before installer creation.
dotnet tool restore
dotnet publish AeroArena3D.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -p:DebugType=None -o "$staging"
if [[ -n ${AEROARENA_SOFTWARE_RENDERER_DIR:-} ]]; then
  mkdir -p "$staging/SoftwareRenderer"
  cp -a "$AEROARENA_SOFTWARE_RENDERER_DIR/." "$staging/SoftwareRenderer/"
fi
# The PFX and its password file must be located outside the repository.
: "${AEROARENA_PFX:?Indique la ruta del certificado privado PFX}"
: "${AEROARENA_PFX_PASSWORD_FILE:?Indique el archivo privado que contiene la contraseña}"
: "${OSSLSIGNCODE:=osslsigncode}"
: "${MAKENSIS:=makensis}"
: "${TIMESTAMP_URL:=http://timestamp.sectigo.com}"
openssl pkcs12 -in "$AEROARENA_PFX" -clcerts -nokeys -passin "file:$AEROARENA_PFX_PASSWORD_FILE" -out "$output/certificate.pem"
openssl x509 -in "$output/certificate.pem" -outform DER -out "$output/CertificadoAeroArena3D.cer"
sign() {
  local artifact="$1"
  local signed="${artifact}.signed"
  "$OSSLSIGNCODE" sign -pkcs12 "$AEROARENA_PFX" -readpass "$AEROARENA_PFX_PASSWORD_FILE" -h sha256 -n 'AeroArena3D 1.0.0' -ts "$TIMESTAMP_URL" -in "$artifact" -out "$signed"
  mv "$signed" "$artifact"
  "$OSSLSIGNCODE" verify -CAfile "$output/certificate.pem" -in "$artifact"
}
sign "$staging/AeroArena3D.exe"
# Replace only this project's generated publication after a successful signature.
if [[ -d $publish ]]; then rm -rf -- "$publish"; fi
mv "$staging" "$publish"
python3 "$root/packaging/generate-nsis-manifest.py" "$publish" "$output/uninstall-files.nsh"
"$MAKENSIS" -V3 "-DUNINSTALL_MANIFEST=$output/uninstall-files.nsh" "-DINSTALLER=$output/Instalar_AeroArena3D.exe" "-DPUBLISH=$publish" "-DICON=$root/Assets/AeroArena3D.ico" "$root/packaging/AeroArena3D.nsi"
sign "$output/Instalar_AeroArena3D.exe"
(cd "$output" && sha256sum win-x64/AeroArena3D.exe Instalar_AeroArena3D.exe CertificadoAeroArena3D.cer > SHA256SUMS.txt)
