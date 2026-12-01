#!/usr/bin/env python3
"""Прибирає секрети зі згенерованого aspirate-output перед комітом (Лаб. 10: «папка aspirate-output без секретів»).

Aspirate кладе значення, які не позначені секретними (JWT-ключ, паролі контейнерів, *_URI), у відкриті ConfigMap, а справжні
Secrets шифрує в aspirate-state.json і розшифровує лише під час `aspirate apply` у файли .*.secrets (їх у git немає).
Скрипт замінює в kustomization.yaml / statefulset.yaml значення ключів PASSWORD, SecretKey, _URI, ConnectionString на <redacted>.
Після санітизації маніфести лишаються читабельними для порівняння, але для розгортання їх треба згенерувати заново
(deploy/k8s/scripts/aspirate-generate.sh).

Використання: python3 deploy/k8s/scripts/sanitize-aspirate-output.py [Platform.AppHost/aspirate-output]
"""
import pathlib, re, sys

root = pathlib.Path(sys.argv[1] if len(sys.argv) > 1 else "Platform.AppHost/aspirate-output")
SECRET_KEY = re.compile(r"(PASSWORD|SECRETKEY|_URI|CONNECTIONSTRING)", re.IGNORECASE)
LITERAL = re.compile(r"^(\s*-\s+)([A-Za-z0-9_\-]+)=(.*)$")     # рядок literals у configMapGenerator: "- KEY=value"
changed = 0
for path in sorted(root.rglob("*.yaml")):
    lines, out = path.read_text(encoding="utf-8").splitlines(), []
    for line in lines:
        m = LITERAL.match(line)
        if m and SECRET_KEY.search(m.group(2)) and m.group(3) != "<redacted>":
            line, changed = f"{m.group(1)}{m.group(2)}=<redacted>", changed + 1
        out.append(line)
    path.write_text("\n".join(out) + "\n", encoding="utf-8")
print(f"замасковано значень: {changed}")
