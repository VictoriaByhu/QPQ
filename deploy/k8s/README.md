# Ручне розгортання sessions-api і gateway

Маніфести цієї теки розгортають у Kubernetes (Docker Desktop, контекст `docker-desktop`) лише `sessions-api` і `gateway`, кожен у двох репліках. Поруч ідуть мінімальні SQL Server і RabbitMQ, без яких sessions-api не стартує.

| Файл | Що описує |
|---|---|
| `configmap.yaml` | `gateway-config` (адреси сервісів за DNS-іменами, середовище) і `sessions-config` |
| `sessions-api-deployment.yaml`, `sessions-api-service.yaml` | sessions-api: 2 репліки, startup/liveness/readiness probes, Service `sessions-api:80 → 8080` |
| `gateway-deployment.yaml`, `gateway-service.yaml` | gateway: 2 репліки, probes, Service `gateway:80 → 8080` |
| `sql-server.yaml` | SQL Server 2022 (emptyDir, тобто дані живуть разом із подом), Service `sql-server:1433` |
| `rabbitmq.yaml` | RabbitMQ 4.2, Service `rabbitmq:5672` |

Секретів у файлах немає. Їх створюють командами нижче.

## 1. Образи

З кореня репозиторію (контекст збірки — корінь):

```powershell
docker build -t sessions-api:v1 -f Services/Sessions/Sessions.Api/Dockerfile .
docker build -t gateway:v1 -f Platform.ApiGateway/Dockerfile .
```

Kubernetes у Docker Desktop бачить локальні образи. Завдяки `imagePullPolicy: IfNotPresent` реєстр не потрібен.

## 2. Секрети

Значення беруться зі змінних середовища, а не з файлів. Ключ JWT має бути **той самий**, що й у локального AppHost (`Parameters:jwt-signing-key`), тоді токен локального Auth Service прийматиметься в кластері (див. п. 5).

```powershell
kubectl config use-context docker-desktop

$SQL_PASSWORD = "<пароль sa: 8+ символів, великі й малі літери, цифри>"
$RABBIT_PASSWORD = "<пароль RabbitMQ>"
$JWT_SIGNING_KEY = (dotnet user-secrets list --project Platform.AppHost | Select-String '^Parameters:jwt-signing-key = (.*)$').Matches[0].Groups[1].Value

$SESSIONS_DB = "Server=sql-server,1433;Database=QPQ_SessionsEf;User ID=sa;Password=$SQL_PASSWORD;TrustServerCertificate=true"
$MESSAGING = "amqp://qpq:$RABBIT_PASSWORD@rabbitmq:5672"

kubectl create secret generic sql-server-secrets --from-literal=MSSQL_SA_PASSWORD="$SQL_PASSWORD"
kubectl create secret generic rabbitmq-secrets --from-literal=RABBITMQ_DEFAULT_USER=qpq --from-literal=RABBITMQ_DEFAULT_PASS="$RABBIT_PASSWORD"
kubectl create secret generic sessions-secrets `
  --from-literal=ConnectionStrings__SessionsDb="$SESSIONS_DB" `
  --from-literal=ConnectionStrings__messaging="$MESSAGING" `
  --from-literal=Jwt__SigningKey="$JWT_SIGNING_KEY"
kubectl create secret generic gateway-secrets --from-literal=Jwt__SigningKey="$JWT_SIGNING_KEY"
```

`kubectl get secret gateway-secrets -o yaml` показує значення лише в Base64. Це кодування, а не шифрування.

## 3. Розгортання

```powershell
kubectl apply -f deploy/k8s/configmap.yaml
kubectl apply -f deploy/k8s/sql-server.yaml -f deploy/k8s/rabbitmq.yaml
kubectl apply -f deploy/k8s/sessions-api-deployment.yaml -f deploy/k8s/sessions-api-service.yaml
kubectl apply -f deploy/k8s/gateway-deployment.yaml -f deploy/k8s/gateway-service.yaml

kubectl get pods -w              # по 2 поди sessions-api і gateway: Running, READY 1/1
kubectl get pods,services
kubectl logs deploy/gateway
```

Поки SQL Server стартує, sessions-api може раз-другий перезапуститися. Обидві репліки одночасно застосовують міграції, тож одна може впасти на «already exists» і після рестарту пройти.

## 4. Перевірки

**Health:**

```powershell
kubectl port-forward service/sessions-api 8081:80
curl http://localhost:8081/health/live; curl http://localhost:8081/health/ready
```

**Відновлення пода.** Deployment одразу створює нову репліку:

```powershell
kubectl delete pod <sessions-api-...>
kubectl get pods -l app=sessions-api
```

**Зупинка БД.** Под лишається `Running`, але стає `0/1` (NotReady) і не перезапускається:

```powershell
kubectl scale deploy/sql-server --replicas=0
kubectl get pods -l app=sessions-api -w      # READY 0/1, RESTARTS не росте
kubectl describe pod <sessions-api-...>      # Readiness probe failed: HTTP probe failed with statuscode: 503
kubectl scale deploy/sql-server --replicas=1 # після старту SQL поди знову 1/1
```

- Readiness (`/health/ready`) перевіряє SQL Server, а liveness (`/health/live`) — лише сам процес. Тому без БД под виходить з endpoints Service, але не рестартує.
- emptyDir втрачає дані разом із подом SQL. Після повернення sessions-api застосовує міграції й seed заново лише при власному рестарті: `kubectl rollout restart deploy/sessions-api`.

**ConfigMap.** Зміни потрапляють у под лише після рестарту, бо `envFrom` читається під час старту контейнера:

```powershell
kubectl edit configmap gateway-config
kubectl rollout restart deploy/gateway
kubectl exec deploy/gateway -- printenv services__sessions-api__http__0
```

## 5. Запит через Gateway з токеном

Auth Service у ручному розгортанні немає. Токен видає **локально запущений** Auth Service: його issuer (`qpq-auth-service`), audience (`qpq-platform`) і ключ підпису збігаються з тими, що в `gateway-secrets`/`sessions-secrets`, тож кластер його приймає.

```powershell
# окремий термінал: локальна платформа (Auth Service + Gateway на https://localhost:7265)
dotnet run --project Platform.AppHost --launch-profile https

$login = Invoke-RestMethod -Method Post -Uri https://localhost:7265/auth/login -ContentType application/json `
  -Body '{"login":"ulya.user","password":"<auth-seed-password>"}'
$TOKEN = $login.accessToken

kubectl port-forward service/gateway 8080:80
curl.exe -i http://localhost:8080/api/sessions                                    # 401, токена немає
curl.exe -i http://localhost:8080/api/sessions -H "Authorization: Bearer $TOKEN"  # 200 через gateway → sessions-api
curl.exe -i http://localhost:8080/api/accepted-swaps -H "Authorization: Bearer $TOKEN"
```

Access-токен живе 15 хв. Коли спливе, треба знову виконати `/auth/login`.

## 6. Прибирання

```powershell
kubectl delete -f deploy/k8s/
kubectl delete secret sessions-secrets gateway-secrets sql-server-secrets rabbitmq-secrets
```
