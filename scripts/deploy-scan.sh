#!/usr/bin/env bash
# deploy-scan.sh — insecure settings in the Kubernetes manifests and the production Dockerfiles
# (docs/adr/adr-049-security-scanning-and-parallel-ci.md). Needs Docker, kubectl and python3.
#
# Scans rendered manifests: a patch file on its own looks insecure because the hardened settings are in the base.
# Not covered: overlays/local (development-only databases) and perf/.
# Accepted findings: deploy/k8s/.trivyignore.yaml.
set -euo pipefail

REPO_ROOT="$(git rev-parse --show-toplevel)"
cd "$REPO_ROOT"

# One pinned version for all scans.
TRIVY=$(grep -oE 'ghcr\.io/aquasecurity/trivy@sha256:[0-9a-f]{64}' .github/workflows/security-scan.yml | head -n 1 || true)
if [[ -z "$TRIVY" ]]; then
    echo "[deploy-scan] no pinned Trivy image in .github/workflows/security-scan.yml" >&2
    exit 1
fi

work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

# Rendered from a copy, so the overlay that enables every component never exists in the repository.
cp -R deploy/k8s "$work/k8s"
mkdir -p "$work/k8s/overlays/all-components" "$work/scan/k8s" "$work/scan/backend" "$work/scan/frontend"
{
    printf 'apiVersion: kustomize.config.k8s.io/v1beta1\nkind: Kustomization\n'
    printf 'resources:\n  - ../example\ncomponents:\n'
    for component in "$work"/k8s/components/*/; do
        printf '  - ../../components/%s\n' "$(basename "$component")"
    done
} > "$work/k8s/overlays/all-components/kustomization.yaml"

for overlay in example all-components; do
    kubectl kustomize "$work/k8s/overlays/$overlay" > "$work/scan/k8s/$overlay.yaml"
done
cp backend/Dockerfile "$work/scan/backend/"
cp frontend/Dockerfile "$work/scan/frontend/"

echo "[deploy-scan] secrets stay out of ConfigMaps, development mode stays off"
python3 "$REPO_ROOT/scripts/configmap-secrets.py" "$work"/scan/k8s/*.yaml

echo "[deploy-scan] manifests and Dockerfiles"
chmod -R a+rX "$work"
# --skip-check-update: the rules built into the pinned image, so that only a version bump changes the result.
# It logs "Falling back to embedded checks" as an error; that is expected.
docker run --rm -v "$work:/work:ro" "$TRIVY" config /work/scan --skip-check-update \
    --ignorefile /work/k8s/.trivyignore.yaml --severity MEDIUM,HIGH,CRITICAL --exit-code 1
