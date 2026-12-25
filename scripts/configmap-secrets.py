"""Fail when a secret setting is present in a ConfigMap: one that some container reads from a Secret, or a known one.

Usage: configmap-secrets.py <rendered manifest>...

Reads the output of `kubectl kustomize`, whose layout is fixed (two-space indentation, sorted keys),
so no YAML package is needed. Called by scripts/deploy-scan.sh.
"""
import re
import sys

# Checked even when no container refers to the Secret any more. New secrets are found through secretKeyRef.
KNOWN = {
    "ApiKeyHashing__Pepper", "ApiKeyHashing__PreviousPepper", "ConnectionStrings__Default", "Jwt__SigningKey",
    "NUXT_OIDC_CLIENT_SECRET", "NUXT_SESSION_PASSWORD", "Notifications__WebhookUrl", "RabbitMq__Host",
    "Redis__ConnectionString",
}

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
            for section in re.findall(r"^(?:data|binaryData):\n((?:(?: .*)?\n)*)", document, re.MULTILINE):
                in_config += [(path, key) for key in re.findall(r"^  ([^\s:]+):", section, re.MULTILINE)]

if not secret_names or not in_config:
    sys.exit("[configmap-secrets] found no secretKeyRef or no ConfigMap: the manifest layout changed, fix this check")

secret_names |= KNOWN
found = sorted({(path, key) for path, key in in_config if key in secret_names})
for path, key in found:
    print(f"[configmap-secrets] {key} is a secret but is set in a ConfigMap ({path})", file=sys.stderr)
print(f"[configmap-secrets] {len(secret_names)} secret names checked against {len(in_config)} ConfigMap keys")
sys.exit(1 if found else 0)
