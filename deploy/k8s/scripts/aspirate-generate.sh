#!/usr/bin/env bash
# Лаб. 10, Частина 1: AppHost -> маніфест Aspire -> Kubernetes-маніфести (aspirate-output) для локального кластера.
#
# Що робить понад «голий» `aspirate generate`:
#  1. Віддалені БД з User Secrets AppHost перекриваються порожніми значеннями — у кластері працюють свої SQL Server і MongoDB.
#  2. Aspire 13 пише в маніфест ресурси `annotated.string` (<ім'я>-uri-encoded), яких aspirate 9.1 не знає, тож у рядках
#     підключення лишалися б плейсхолдери {mongo-password-uri-encoded.value}. Тут вони замінюються самим паролем
#     (згенеровані паролі не містять символів, що ламають URI).
#  3. Образи збираються через podman і пушаться в локальний реєстр localhost:5001 (див. README, розділ «Лаб. 10»).
#
# Використання (з кореня репозиторію):
#   export ASPIRATE_SECRET_PASSWORD='<пароль, яким aspirate шифрує aspirate-state.json>'
#   deploy/k8s/scripts/aspirate-generate.sh            # з побудовою образів
#   SKIP_BUILD=1 deploy/k8s/scripts/aspirate-generate.sh   # лише маніфести
set -euo pipefail

: "${ASPIRATE_SECRET_PASSWORD:?задайте ASPIRATE_SECRET_PASSWORD}"
REGISTRY="${REGISTRY:-localhost:5001}"
TAG="${TAG:-v1}"

export DOTNET_ROLL_FORWARD=Major          # aspirate зібраний під .NET 9, на машині може бути лише новіший runtime
export ConnectionStrings__UserSkillsDb= ConnectionStrings__CatalogDb= ConnectionStrings__MatchingDb= \
       ConnectionStrings__IdentityDb= ConnectionStrings__IdentityServerDb=

cd "$(dirname "$0")/../../../Platform.AppHost"

dotnet run --no-launch-profile -- --publisher manifest --output-path manifest.json

python3 - <<'PY'
import json, re
m = json.load(open("manifest.json", encoding="utf-8"))
aliases = {k: v["value"] for k, v in m["resources"].items() if v.get("type") == "annotated.string"}
text = json.dumps({**m, "resources": {k: v for k, v in m["resources"].items() if k not in aliases}}, ensure_ascii=False)
for name, value in aliases.items():
    text = text.replace("{%s.value}" % name, value)
assert not re.search(r"\{[^{}\"]*-uri-encoded\.value\}", text), "лишилися нерозгорнуті uri-encoded плейсхолдери"
json.dump(json.loads(text), open("manifest.json", "w", encoding="utf-8"), indent=2, ensure_ascii=False)
PY

EXTRA=()
[ "${SKIP_BUILD:-0}" = 1 ] && EXTRA+=(--skip-build)

rm -rf aspirate-output
aspirate generate -m manifest.json --non-interactive --disable-state --secret-password "$ASPIRATE_SECRET_PASSWORD" \
  --container-builder podman --container-registry "$REGISTRY" --container-image-tag "$TAG" \
  --image-pull-policy IfNotPresent --include-dashboard false -o aspirate-output "${EXTRA[@]}"
