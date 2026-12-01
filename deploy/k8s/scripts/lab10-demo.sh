#!/usr/bin/env bash
# Лаб. 10: демонстрація контрольних точок ручного деплою (Частини 2–3). Вивід зберігається в docs/lab10/evidence/.
# Передумова: застосовано deploy/k8s (див. README, розділ «Лаб. 10»).
set -uo pipefail
cd "$(dirname "$0")/../../.."
E=docs/lab10/evidence; mkdir -p "$E"
pods() { kubectl get pods -l "$1" -o wide --no-headers | awk '{printf "  %-34s READY=%-4s %-9s RESTARTS=%s\n",$1,$2,$3,$4}'; }

{ echo '$ kubectl get pods,services   # після ручного розгортання'; kubectl get pods,services; } > "$E/part2-manual-pods-services.txt" 2>&1

KEY=$(kubectl get secret gateway-secrets -o jsonpath='{.data.Jwt__SecretKey}' | base64 -d)
TOKEN=$(JWT_SECRET_KEY="$KEY" python3 deploy/k8s/scripts/mint-jwt.py admin)
kubectl port-forward service/gateway 8080:80 >/tmp/pf-manual.log 2>&1 & PF=$!; sleep 4
{
  echo '$ kubectl port-forward service/gateway 8080:80'
  echo '$ curl -i http://localhost:8080/api/skills                       # без токена'; curl -si localhost:8080/api/skills | head -n 1
  echo; echo '$ curl -H "Authorization: Bearer <JWT>" "http://localhost:8080/api/skills?pageSize=2"   # Gateway -> catalog-api'
  curl -s -w '\nHTTP %{http_code}\n' -H "Authorization: Bearer $TOKEN" "localhost:8080/api/skills?pageSize=2" | cut -c1-500
  echo; echo '$ kubectl logs deploy/gateway | grep catalog   # service discovery: ім'"'"'я Service -> адреса'
  kubectl logs deploy/gateway | grep -o '"targetUrl":"http://catalog-api[^"]*"' | sort -u
} > "$E/part3-manual-gateway-api-skills.txt" 2>&1

{
  echo '### 1. Видалення пода: Deployment одразу створює новий'
  pods app=catalog-api; V=$(kubectl get pods -l app=catalog-api -o name | head -n 1)
  echo "\$ kubectl delete $V"; kubectl delete "$V" --wait=false
  sleep 3; pods app=catalog-api
  kubectl wait --for=condition=ready pod -l app=catalog-api --timeout=120s >/dev/null; echo '  ...через кілька секунд:'; pods app=catalog-api

  echo; echo '### 2. База недоступна: readiness -> NotReady, але БЕЗ перезапуску (liveness не залежить від залежностей)'
  echo '$ kubectl scale deploy/sql --replicas=0'; kubectl scale deploy/sql --replicas=0
  sleep 100; pods app=catalog-api   # SQL гасне ~30 с + 3 невдалі проби readiness по 10 с
  echo '$ kubectl get endpoints catalog-api   # NotReady поди виключені з Service'; kubectl get endpoints catalog-api --no-headers 2>/dev/null | awk '{print "  "$0}'
  echo '$ curl -H "Authorization: Bearer <JWT>" http://localhost:8080/api/skills'
  curl -s -o /dev/null -w '  HTTP %{http_code} (у Service немає готових подів)\n' -m 40 -H "Authorization: Bearer $TOKEN" localhost:8080/api/skills
  echo '$ kubectl describe pod -l app=catalog-api | grep -i "readiness probe failed"'; kubectl describe pod -l app=catalog-api | grep -i "readiness probe failed" | head -n 2 | cut -c1-200

  echo; echo '### 3. База повернулась: поди знову Ready, без жодного перезапуску'
  echo '$ kubectl scale deploy/sql --replicas=1'; kubectl scale deploy/sql --replicas=1
  kubectl wait --for=condition=ready pod -l app=catalog-api --timeout=240s >/dev/null; pods app=catalog-api
  curl -s -o /dev/null -w '  HTTP %{http_code}\n' -H "Authorization: Bearer $TOKEN" localhost:8080/api/skills
} > "$E/part2-manual-self-healing-readiness.txt" 2>&1

{
  echo '### Зміна ConfigMap видна контейнеру лише після rollout restart'
  echo '$ kubectl get secret gateway-secrets -o jsonpath={.data.Jwt__SecretKey}   # Base64, не шифрування:'
  echo "  <Base64-рядок, ${#KEY} символів після декодування — значення не показуємо>"
  echo '$ ... | base64 -d   # декодується назад (довжина ключа, значення не показуємо):'; printf '  %s символів\n' "${#KEY}"
  echo '$ kubectl exec deploy/gateway -- printenv Jwt__SecretKey | wc -c   # Secret став змінною оточення'; kubectl exec deploy/gateway -- printenv Jwt__SecretKey | wc -c
  echo '$ kubectl patch configmap gateway-config -p DEMO_FLAG=v1  (демо: додаємо в ConfigMap тимчасовий ключ DEMO_FLAG, реальну конфігурацію не чіпаємо)'
  kubectl patch configmap gateway-config --type merge -p '{"data":{"DEMO_FLAG":"v1"}}' >/dev/null
  echo -n '  до rollout restart:  '; kubectl exec deploy/gateway -- printenv DEMO_FLAG 2>&1 | head -n 1
  kubectl rollout restart deploy/gateway >/dev/null; kubectl rollout status deploy/gateway --timeout=120s | tail -n 1
  echo -n '  після rollout restart: '; kubectl exec deploy/gateway -- printenv DEMO_FLAG 2>&1 | head -n 1
  kubectl patch configmap gateway-config --type json -p '[{"op":"remove","path":"/data/DEMO_FLAG"}]' >/dev/null
  kubectl rollout restart deploy/gateway >/dev/null; kubectl rollout status deploy/gateway --timeout=120s | tail -n 1
} > "$E/part3-manual-config-secret.txt" 2>&1
kill $PF 2>/dev/null; echo "готово: $E"
