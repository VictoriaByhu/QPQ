# Ручне розгортання платформи в Kubernetes

У цій папці містяться ручні Kubernetes-маніфести для розгортання мікросервісів `Platform.ApiGateway` (`gateway`) та `Payments.Api` (`payments-api`).

## 1. Збірка Docker-образів

З кореня репозиторію зберіть локальні образи:

```bash
docker build -t gateway:v1 -f Platform.ApiGateway/Dockerfile .
docker build -t payments-api:v1 -f Services/Payments/Payments.Api/Dockerfile .
```

## 2. Створення Secrets (поза репозиторієм)

Секрети створюються безпосередньо в кластері, щоб паролі та ключі не потрапили в Git:

```bash
kubectl create secret generic payments-secrets \
  --from-literal=ConnectionStrings__PaymentsDb="$PAYMENTS_DB"

kubectl create secret generic gateway-secrets \
  --from-literal=Jwt__SecretKey="$JWT_SECRET_KEY"
```

## 3. Застосування маніфестів

```bash
kubectl apply -f deploy/k8s/configmap.yaml
kubectl apply -f deploy/k8s/payments-api-deployment.yaml -f deploy/k8s/payments-api-service.yaml
kubectl apply -f deploy/k8s/gateway-deployment.yaml -f deploy/k8s/gateway-service.yaml
```

## 4. Перевірка роботи кластера

Перевірте статус подів (має бути по 2 репліки в статусі `1/1 Running`) та сервісів (`ClusterIP`):

```bash
kubectl get pods,services
```

Перевірка самовідновлення (Deployment автоматично підніме новий под):

```bash
kubectl delete pod <pod-name>
kubectl get pods
```

## 5. Доступ через port-forward

```bash
kubectl port-forward service/gateway 8080:80
```

Після цього перевірте доступність:
- `http://localhost:8080/health/ready`

## 6. Очищення ресурсів

```bash
kubectl delete -f deploy/k8s/
kubectl delete secret payments-secrets gateway-secrets
```