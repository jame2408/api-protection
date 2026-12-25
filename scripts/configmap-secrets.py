"""Fail when a setting that some container reads from a Secret is also present in a ConfigMap.

Usage: configmap-secrets.py <rendered manifest>...

Reads the output of `kubectl kustomize`, whose layout is fixed (two-space indentation, sorted keys),
so no YAML package is needed. Called by scripts/deploy-scan.sh.
"""
import re
import sys

secret_names = set()
in_config = []

for path in sys.argv[1:]:
    with open(path, encoding="utf-8") as manifest:
        documents = re.split(r"^---$", manifest.read(), flags=re.MULTILINE)
    for document in documents:
        # A container setting is named by the variable; the key inside the Secret may differ, so both count.
        for name, key in re.findall(
                r"- name: (\S+)\n\s+valueFrom:\n\s+secretKeyRef:\n\s+key: (\S+)", document):
            secret_names.update((name, key))
        if re.search(r"^kind: ConfigMap$", document, re.MULTILINE):
            data = re.search(r"^(?:data|binaryData|stringData):\n((?:[ \n].*\n?)*)", document, re.MULTILINE)
            keys = re.findall(r"^  ([^\s:]+):", data[1], re.MULTILINE) if data else []
            in_config += [(path, key) for key in keys]

if not secret_names or not in_config:
    sys.exit("[configmap-secrets] found no secretKeyRef or no ConfigMap: the manifest layout changed, fix this check")

found = sorted({(path, key) for path, key in in_config if key in secret_names})
for path, key in found:
    print(f"[configmap-secrets] {key} is a secret but is set in a ConfigMap ({path})", file=sys.stderr)
print(f"[configmap-secrets] {len(secret_names)} secret names checked against {len(in_config)} ConfigMap keys")
sys.exit(1 if found else 0)
