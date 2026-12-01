# deploy/k8s: ручне розгортання QPQ у Kubernetes (Лаб. 10)

Власні маніфести для `gateway` і `catalog-api` (+ мінімальна інфраструктура). Маніфести, згенеровані aspirate, лежать у [Platform.AppHost/aspirate-output](../../Platform.AppHost/aspirate-output); порівняння й пояснення — у кореневому [README](../../README.md#лаб-10-розгортання-в-kubernetes-aspir8aspirate-і-ручний-деплой).

| Файл | Що в ньому |
|---|---|
| `catalog-api-deployment.yaml`, `gateway-deployment.yaml` | Deployment: `replicas: 2`, `imagePullPolicy: IfNotPresent`, `containerPort: 8080`, `livenessProbe` → `/health/live`, `readinessProbe` → `/health/ready`, `startupProbe` → `/health/startup`; `envFrom` із ConfigMap і Secret |
| `catalog-api-service.yaml`, `gateway-service.yaml` | ClusterIP Service: `selector: app: …`, `port: 80` → `targetPort: 8080`; ім'я Service = DNS-ім'я (`http://catalog-api`) |
| `configmap.yaml` | `catalog-config` і `gateway-config`: `ASPNETCORE_ENVIRONMENT`, `Auth__Mode`, адреси сервісів `services__catalog-api__http__0: "http://catalog-api"` тощо |
| `infra/` | SQL Server (PVC), Redis, RabbitMQ для ручного деплою |
| `aspirate-extras/` | Job ініціалізації БД UserSkills для варіанта з aspirate |
| `scripts/` | генерація aspirate, створення Secrets, тестовий JWT, демонстрація контрольних точок |

## Secrets: тільки через kubectl, значень у репозиторії немає

```bash
# рядок підключення catalog-api (Лаб. 03) — із змінної оточення, у YAML не потрапляє
export CATALOG_DB='Server=sql,1433;User ID=sa;Password=<пароль SQL Server>;TrustServerCertificate=true;Initial Catalog=QPQ_CatalogEf'
kubectl create secret generic catalog-secrets \
  --from-literal=ConnectionStrings__CatalogDb="$CATALOG_DB" \
  --from-literal=ConnectionStrings__redis='redis:6379,password=<пароль Redis>' \
  --from-literal=ConnectionStrings__messaging='amqp://qpq:<пароль RabbitMQ>@messaging:5672' \
  --from-literal=Jwt__SecretKey='<ключ підпису JWT з Лаб. 09>'
kubectl create secret generic gateway-secrets \
  --from-literal=Jwt__SecretKey='<ключ підпису JWT з Лаб. 09>'
# інфраструктура: sql-secrets (MSSQL_SA_PASSWORD), redis-secrets (REDIS_PASSWORD), rabbitmq-secrets (RABBITMQ_DEFAULT_USER/PASS)
```

Усі п'ять Secrets разом із випадковими паролями створює [scripts/create-manual-secrets.sh](scripts/create-manual-secrets.sh) (той самий `kubectl create secret generic`). Secrets підключено до контейнерів через `envFrom.secretRef`, ConfigMap — через `envFrom.configMapRef`.

> Secret за замовчуванням лише закодований у Base64, а не зашифрований: `kubectl get secret gateway-secrets -o yaml` показує значення, яке декодується `base64 -d`. У production — шифрування etcd або зовнішні сховища (Vault, Key Vault).

## Розгортання

```bash
podman --cgroup-manager=cgroupfs build -t catalog-api:v1 -f Services/Catalog/Catalog.Api/Dockerfile .   # контекст — корінь репозиторію
podman --cgroup-manager=cgroupfs build -t gateway:v1     -f Platform.ApiGateway/Dockerfile .
# kind: завантажити локальні образи у вузол (див. кореневий README) — тому imagePullPolicy: IfNotPresent

deploy/k8s/scripts/create-manual-secrets.sh
kubectl apply -f deploy/k8s/infra
kubectl apply -f deploy/k8s
kubectl get pods,services
kubectl describe pod -l app=catalog-api                  # події, стан liveness/readiness

kubectl port-forward service/gateway 8080:80
curl -H "Authorization: Bearer $TOKEN" http://localhost:8080/api/skills   # Gateway → catalog-api (аналог /api/products)
kubectl logs deploy/gateway | grep catalog
```

Токен для curl: `JWT_SECRET_KEY=$(kubectl get secret gateway-secrets -o jsonpath='{.data.Jwt__SecretKey}' | base64 -d) python3 deploy/k8s/scripts/mint-jwt.py admin`.

## Контрольні точки

- `kubectl delete pod <catalog-api-…>` — Deployment одразу створює новий.
- `kubectl scale deploy/sql --replicas=0` — поди `catalog-api` залишаються `Running`, але стають `0/1` (readiness) і виходять із Endpoints; `RESTARTS` не зростає (liveness не залежить від бази). Це видно не одразу: ~30 с гасне SQL Server + три невдалі проби по 10 с.
- Зміна `configmap.yaml` діє на контейнер лише після `kubectl rollout restart deploy/gateway`.

Результати прогонів — у [docs/lab10/evidence](../../docs/lab10/evidence), автоматично відтворюються [scripts/lab10-demo.sh](scripts/lab10-demo.sh).
