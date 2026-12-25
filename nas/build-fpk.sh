#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "$0")/.." && pwd)"
VERSION="${CFIP_VERSION:-1.0.0}"
VERSION="${VERSION#v}"
ARCH="${CFIP_ARCH:-amd64}"
STAGE="${ROOT}/nas/build/cfipclient"

case "${ARCH}" in
  amd64) DOTNET_RID="linux-x64" ;;
  arm64) DOTNET_RID="linux-arm64" ;;
  *) echo "CFIP_ARCH must be amd64 or arm64" >&2; exit 2 ;;
esac

echo "==> build frontend"
npm --prefix "${ROOT}/web" ci
npm --prefix "${ROOT}/web" run build

echo "==> publish server (${DOTNET_RID})"
rm -rf "${STAGE}"
mkdir -p "${STAGE}"
dotnet publish "${ROOT}/server/cfip-server.csproj" -c Release -r "${DOTNET_RID}" --self-contained true \
  -p:PublishSingleFile=true -p:DebugType=none -p:Version="${VERSION}" -p:InformationalVersion="${VERSION}" \
  -o "${STAGE}/app/bin"

echo "==> assemble ${STAGE}"
cp -a "${ROOT}/nas/fpk/." "${STAGE}/"
mkdir -p "${STAGE}/app/ui"
cp -a "${ROOT}/web/dist/." "${STAGE}/app/ui/"
cp "${ROOT}/nas/update_fpk.sh" "${STAGE}/app/bin/update_fpk.sh"
printf '%s\n' "${VERSION}" > "${STAGE}/app/bin/version"
chmod +x "${STAGE}/app/bin/"* "${STAGE}/cmd/"*

sed -i "s/^version=.*/version=${VERSION}/" "${STAGE}/manifest"

echo "==> build fpk"
cd "${STAGE}"
if command -v fnpack >/dev/null 2>&1; then
  FNPACK_BIN="$(command -v fnpack)"
else
  mkdir -p "${ROOT}/nas/build"
  FNPACK_BIN="${ROOT}/nas/build/fnpack"
  echo "==> fnpack not found, downloading 1.2.3"
  curl -fL "https://static2.fnnas.com/fnpack/fnpack-1.2.3-linux-amd64" -o "${FNPACK_BIN}"
  chmod +x "${FNPACK_BIN}"
fi
"${FNPACK_BIN}" build
find . -maxdepth 1 -name '*.fpk' -print
