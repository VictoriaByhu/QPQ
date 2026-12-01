#!/usr/bin/env bash
# Лаб. 10, Частина 3: Secrets для ручного деплою створюються командою kubectl, щоб значення не потрапили в YAML у репозиторії.
# Паролі генеруються випадково при кожному запуску; ключ підпису JWT можна передати змінною JWT_SECRET_KEY (за замовчуванням — випадковий).
#   deploy/k8s/scripts/create-manual-secrets.sh
# Перевірка, що Secret лише закодований у Base64:  kubectl get secret gateway-secrets -o jsonpath='{.data.Jwt__SecretKey}' | base64 -d
set -euo pipefail

rand() { openssl rand -hex 16; }
SQL_PASSWORD="$(rand)Aa1"                       # SQL Server вимагає великі/малі літери й цифри
REDIS_PASSWORD="$(rand)"
RABBIT_PASSWORD="$(rand)"
JWT_SECRET_KEY="${JWT_SECRET_KEY:-$(rand)$(rand)}"

# Рядок підключення з методички зберігається в змінній оточення CATALOG_DB (тут її формуємо з згенерованого пароля).
CATALOG_DB="Server=sql,1433;User ID=sa;Password=${SQL_PASSWORD};TrustServerCertificate=true;Initial Catalog=QPQ_CatalogEf"

recreate() { kubectl delete secret "$1" --ignore-not-found >/dev/null; kubectl create secret generic "$@"; }

recreate sql-secrets      --from-literal=MSSQL_SA_PASSWORD="$SQL_PASSWORD"
recreate redis-secrets    --from-literal=REDIS_PASSWORD="$REDIS_PASSWORD"
recreate rabbitmq-secrets --from-literal=RABBITMQ_DEFAULT_USER=qpq --from-literal=RABBITMQ_DEFAULT_PASS="$RABBIT_PASSWORD"
recreate catalog-secrets \
  --from-literal=ConnectionStrings__CatalogDb="$CATALOG_DB" \
  --from-literal=ConnectionStrings__redis="redis:6379,password=${REDIS_PASSWORD}" \
  --from-literal=ConnectionStrings__messaging="amqp://qpq:${RABBIT_PASSWORD}@messaging:5672" \
  --from-literal=Jwt__SecretKey="$JWT_SECRET_KEY"       # catalog-api сам перевіряє підпис токена (Лаб. 09)
recreate gateway-secrets  --from-literal=Jwt__SecretKey="$JWT_SECRET_KEY"
