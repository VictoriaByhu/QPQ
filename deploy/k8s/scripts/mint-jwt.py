#!/usr/bin/env python3
"""Видає тестовий JWT (HS256) для перевірки платформи в кластері (Лаб. 10).

Auth.Api у Production не сіє користувачів і вимагає підтвердження пошти, тому для curl-перевірки токен підписується
тим самим ключем, що й у Auth.Api (Jwt__SecretKey), і проходить локальну валідацію кожного мікросервісу
(issuer qpq-auth, audience qpq-platform, claim role -> матриця прав Platform.Security).

Використання:  JWT_SECRET_KEY=... python3 deploy/k8s/scripts/mint-jwt.py [роль]     (за замовчуванням admin)
"""
import base64, hashlib, hmac, json, os, sys, time

def b64(data: bytes) -> str:
    return base64.urlsafe_b64encode(data).rstrip(b"=").decode()

key = os.environ.get("JWT_SECRET_KEY")
if not key:
    sys.exit("Задайте JWT_SECRET_KEY (значення Jwt__SecretKey із Secret/ConfigMap кластера)")
role = sys.argv[1] if len(sys.argv) > 1 else "admin"
now = int(time.time())
header = {"alg": "HS256", "typ": "JWT"}
payload = {"sub": "lab10-demo", "unique_name": "lab10-demo", "role": role,
           "iss": "qpq-auth", "aud": "qpq-platform", "iat": now, "nbf": now, "exp": now + 3600}
signing_input = f"{b64(json.dumps(header, separators=(',', ':')).encode())}.{b64(json.dumps(payload, separators=(',', ':')).encode())}"
signature = hmac.new(key.encode(), signing_input.encode(), hashlib.sha256).digest()
print(f"{signing_input}.{b64(signature)}")
