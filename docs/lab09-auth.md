# Лаб. 09: автентифікація та авторизація в мікросервісній архітектурі

Усі запити клієнтів проходять через YARP Gateway (`http://localhost:5000`). Gateway перевіряє JWT, а **кожен мікросервіс перевіряє його ще раз самостійно** (підпис, issuer, audience, строк дії) і сам вирішує, чи дозволено дію — без запитів до провайдера токенів на кожен виклик.

## Адаптація під QPQ

Методичка оперує замовленнями, товарами й платежами. У QPQ ті самі ролі виконують наші сервіси:

| Ресурс (resource server) | Сервіс | Permissions |
|---|---|---|
| `catalog-api` | Catalog.Api | `catalog:read`, `create`, `update`, `delete`, `curate` |
| `userskills-api` | UserSkills.Api | `userskills:read`, `create`, `update`, `delete`, `approve` |
| `matching-api` | Matching.WebApi | `matches:read`, `generate`, `update`, `manage` |
| `payments-api` | Payments.Api (заглушка для матриці) | `payments:read`, `process`, `refund` |

Матриця «роль → permissions» одна, у `Platform.Security/RolePermissionMatrix.cs`: нею користуються мікросервіси (режим Jwt), тести й Pulumi-проєкт (Keycloak).

| Роль | catalog | userskills | matching | payments |
|---|---|---|---|---|
| admin | усе | усе | усе | усе |
| manager | read, update, curate | read, update, approve | read, generate, update | — |
| user | read | read, create | read, generate | — |
| guest | read | — | — | — |

Кожен ендпоінт (40 штук) позначений `[RequirePermission(Permissions.X.Y)]`. Атрибут — це `AuthorizeAttribute` із політикою, що збігається з назвою permission; `PermissionAuthorizationHandler` дістає права з токена локально (`PermissionResolver`).

## Один код — три провайдери (`Auth:Mode`)

| Режим | Провайдер | Звідки права |
|---|---|---|
| `Jwt` (за замовчуванням) | `Auth.Api`: ASP.NET Identity + власний JWT (HS256) | ролі токена → матриця |
| `IdentityServer` | Duende IdentityServer, `http://localhost:5100` | scopes: `x.read` → `x:read`, `x.write` → решта прав ресурсу |
| `Keycloak` | Keycloak, realm `DevRealmDrivers`, `http://localhost:8080` | claim `authorization.permissions` (RPT) |
| `None` | — | без захисту (для порівняння) |

Режим задається `Auth:Mode` (User Secrets `Platform.AppHost` або змінна `Auth__Mode`); AppHost піднімає лише потрібний провайдер і передає всім сервісам режим та спільний секрет JWT (`jwt-secret`, генерується Aspire).

## Частина 1. Auth Service (`Services/Auth/Auth.Api`)

- ASP.NET Identity, окрема база `IdentityDb` (`QPQ_Identity`), міграція `InitialIdentity` застосовується при старті. Ролі `User`/`Admin` створюються при старті; у Development сіються `admin` і `alice` (паролі в `appsettings.Development.json` / User Secrets).
- Access token — 15 хв (тіло відповіді). Refresh token — 7 діб, у базі зберігається лише SHA-256 хеш, у браузер іде HttpOnly cookie `refreshToken` (SameSite=Strict, Path=/auth).
- Ротація: кожен `refresh-token` видає новий refresh і відкликає старий. Повторне використання відкликаного токена вважається крадіжкою: відкликаються **усі** токени користувача.
- Ендпоінти: `register`, `login`, `refresh-token`, `revoke-token`, `logout`, `verify-email`, `resend-verification`, `forgot-password`, `reset-password`, `change-password`; `/users` (CRUD), `/users/{id}/refresh-tokens`, `/users/{id}/roles` (GET/POST/DELETE).
- Лист із посиланням на підтвердження/скидання йде у `MockEmailService` (в Development видно на `GET /auth/dev/outbox`). Токени листів одноразові (після використання змінюється security stamp) і живуть 2 години. Вхід до підтвердження пошти — 403, п'ять невдалих спроб — блокування (423).
- Gateway: `/auth/**` — анонімно, `/users/**` — з токеном; інші маршрути вимагають токена (`AuthorizationPolicy: authenticated`). Gateway прибирає клієнтський `X-User-Id` і підставляє значення з `sub`.

Запуск: `dotnet run --project Platform.AppHost --launch-profile http` (режим `Jwt`). Docker-образ: `docker build -f Services/Auth/Auth.Api/Dockerfile -t qpq-auth-api .` з кореня репозиторію.

## Частина 2. Duende IdentityServer (`Platform.IdentityServer`)

- Шаблон `duende-is-aspid` (Quickstart UI + ASP.NET Identity) на SQL Server. База `IdentityServerDb`, **три EF-контексти** з окремими міграціями в `Data/Migrations/{PersistedGrantDb,ConfigurationDb,ApplicationDb}`: `PersistedGrantDbContext`, `ConfigurationDbContext`, `ApplicationDbContext`.
- Клієнти: `postman` (Authorization Code + PKCE, секрет), `aggregator_service` (Client Credentials, лише `*.read`), `swagger` (публічний, PKCE). ApiResources `catalog-api`, `userskills-api`, `matching-api`, `payments-api` задають `aud`; ApiScopes `catalog.read/.write`, `userskills.read/.write`, `matches.read/.write`, `payments.read/.write`.
- Сервіси валідують токен через Authority (`http://localhost:5100`, JWKS із discovery) і мають scope-політики. У проєкті IdentityServer ліцензійний ключ не потрібен для розробки (у логу буде попередження про відсутність ліцензії).
- Aggregator у режимі `IdentityServer` сам отримує токен Client Credentials (`Platform.Aggregator/Security/ClientCredentialsTokenProvider.cs`, кеш до кінця строку дії) і додає його до gRPC-викликів сервісів через `ClientCredentialsHandler`. gRPC-ендпоінти сервісів у цій лабораторній не захищені (авторизація лише на REST-контролерах), тож токен там передається, але не вимагається.
- Запуск: `dotnet user-secrets set "Auth:Mode" "IdentityServer" --project Platform.AppHost`, далі AppHost. Отримати токен: Postman → «2. IdentityServer».

## Частина 3. Keycloak + Pulumi (`infra/keycloak`)

Траєкторія A: Keycloak піднімає AppHost (`Auth:Mode=Keycloak`, порт 8080, пароль адміна — параметр `keycloak-admin-password`), а **весь realm описаний кодом** у Pulumi (C#).

```bash
# Локальний backend Pulumi, без хмарного акаунта
export PATH=$HOME/.pulumi/bin:$PATH PULUMI_CONFIG_PASSPHRASE=<будь-яка фраза>
cd infra/keycloak
pulumi login --local
pulumi stack select dev --create
pulumi config set keycloak:password <пароль адміна Keycloak> --secret   # значення параметра keycloak-admin-password з Dashboard
pulumi preview
pulumi up
pulumi stack output                                   # Issuer, TokenEndpoint, ResourceServers, TestUsers
pulumi stack output PostmanClientSecret --show-secrets
```

Що створює стек: realm `DevRealmDrivers` (токен 15 хв); 4 resource servers (клієнти з Authorization Services) зі scopes-permissions і ресурсом; realm-ролі `admin/manager/user/guest`; на кожен ресурс — role policy на роль і scope-permission «роль → дозволені scopes»; клієнти `swagger` (public+PKCE), `postman`, `aggregator_service` (через `ClientFactory`); користувачі `admin.user`, `manager.user`, `user.user`, `guest.user` (пароль зі стекової конфігурації `testUserPassword`, за замовчуванням `Passw0rd!`, лише для розробки).

Практичні нюанси, на які я натрапив:
- Decision strategy сервера ресурсів — `AFFIRMATIVE`: з `UNANIMOUS` дозволи інших ролей на той самий ресурс блокують усіх, і Keycloak відповідає `access_denied`.
- Для **локального** контейнера master-realm вимагає HTTPS для запитів не з localhost контейнера (Pulumi отримує 403 при вході). Одноразово: `podman exec <keycloak> /opt/keycloak/bin/kcadm.sh config credentials --server http://localhost:8080 --realm master --user admin --password <пароль>` і `... kcadm.sh update realms/master -s sslRequired=NONE`.
- Отримання прав: логін користувача (`password grant` через `postman`) → обмін на RPT (`grant_type=urn:ietf:params:oauth:grant-type:uma-ticket`, `audience=<resource server>`). RPT містить `authorization.permissions[].scopes`, які читає `PermissionAuthorizationHandler`. Якщо в користувача немає жодного права на ресурс (наприклад, `user` на `payments-api`), Keycloak не видає RPT взагалі (`access_denied`).

## Postman

`docs/postman/QPQ-Lab09.postman_collection.json`: папки для Auth Service (login зберігає токен у змінну), IdentityServer (Client Credentials), Keycloak (логін чотирьох ролей і RPT для `catalog-api`) та набір запитів матриці; змінна `{{token}}` підставляється в заголовок Authorization.

## Перевірка матриці (фактичні коди, живі сервіси)

Виклики: Catalog.Api (`GET/POST /api/categories`, `PUT/DELETE /api/skills/999999`) і Payments.Api (`GET /api/payments`, `POST /api/payments/process`). Для `PUT` код 400 означає, що **авторизацію пройдено**, а відхилено вже тіло запиту (404 для DELETE — те ж саме: запису з таким id немає). Саме 403 означає відмову за правами.

**Режим Keycloak** (RPT на `catalog-api` і `payments-api`; «n/rpt» — Keycloak не видав RPT, доступу немає):

| Роль | GET | POST | PUT | DELETE | payments GET | payments POST |
|---|---|---|---|---|---|---|
| admin | 200 | 400 | 400 | 404 | 200 | 400¹ |
| manager | 200 | **403** | 400 (дозволено) | **403** | n/rpt | n/rpt |
| user | 200 | 403 | 403 | 403 | n/rpt | n/rpt |
| guest | 200 | 403 | 403 | 403 | n/rpt | n/rpt |
| без токена | 401 | | | | | |

¹ У цьому прогоні тіло було порожнім `{}` — 400 від валідації, тобто авторизацію пройдено (у режимі Jwt той самий виклик із коректним тілом `{"amount":10,"currency":"USD"}` дав 201). POST categories у admin — 400, бо в тестовому тілі немає обов'язкових полів: авторизація пройдена. Менеджер: **PUT проходить, DELETE — 403**, як вимагає завдання.

**Режим Jwt** (Auth Service, ролі `User`/`Admin`):

| Роль | GET | POST | PUT | DELETE | payments GET | payments POST |
|---|---|---|---|---|---|---|
| admin | 200 | 400 | 400 | 404 | 200 | 201 |
| alice (User) | 200 | 403 | 403 | 403 | 403 | 403 |
| без токена | 401 | | | | | |

**Режим IdentityServer** (токен `aggregator_service`, scope `catalog.read`): без токена 401; `GET /api/skills` — 200; `POST /api/categories` — 403.

## Декодовані токени

**Auth Service (Identity, admin)**

```json
{
 "sub": "19a1e054-12de-47ac-a091-7eeecc165190",
 "unique_name": "admin",
 "jti": "56119c62-001f-4f7a-95b2-004caab0d9af",
 "email": "admin@qpq.local",
 "role": ["User", "Admin"],
 "nbf": 1796088563, "exp": 1796089463,
 "iss": "qpq-auth", "aud": "qpq-platform"
}
```

**IdentityServer, Client Credentials (`aggregator_service`) — немає `sub`, бо користувача немає**

```json
{
 "iss": "http://localhost:5100",
 "aud": ["catalog-api", "matching-api", "userskills-api"],
 "scope": ["catalog.read", "matches.read", "userskills.read"],
 "client_id": "aggregator_service",
 "nbf": 1796089047, "exp": 1796092647
}
```

**Keycloak, RPT менеджера для `catalog-api`**

```json
{
 "iss": "http://localhost:8080/realms/DevRealmDrivers",
 "aud": "catalog-api",
 "azp": "postman",
 "preferred_username": "manager.user",
 "realm_access": { "roles": ["manager"] },
 "authorization": {
  "permissions": [
   { "rsname": "catalog-api", "scopes": ["catalog:update", "catalog:curate", "catalog:read"] }
  ]
 }
}
```

Менеджер не має `catalog:delete` (звідси DELETE → 403) і `catalog:create`.

## Відповіді на контрольні питання

**Автентифікація й авторизація.** Автентифікація відповідає «хто ти», авторизація — «що тобі можна». В архітектурі це розділено: провайдер (Auth Service / IdentityServer / Keycloak) автентифікує й видає токен, а кожен сервіс сам авторизує дію за правами з токена.

**Чому JWT перевіряють і на Gateway, і в сервісі.** Gateway — лише одна з точок входу; сервіс можна викликати напряму (інший сервіс, внутрішня мережа, помилка маршрутизації). Zero trust: сервіс не довіряє тому, що «Gateway вже перевірив», і перевіряє підпис, issuer, audience та строк локально за публічним ключем (JWKS) або спільним секретом.

**Access і refresh токени.** Access короткоживучий (15 хв), без відкликання на льоту — тому й короткий. Refresh довгоживучий (7 діб), зберігається на сервері як хеш, тож його можна відкликати; ротація при кожному оновленні та виявлення повторного використання обмежують шкоду від викраденого токена. Refresh у HttpOnly-cookie недоступний скриптам (захист від XSS); SameSite=Strict і Path=/auth зменшують ризик CSRF.

**Чому токени листів одноразові.** Посилання підтвердження/скидання не повинно працювати двічі: після використання змінюється security stamp користувача, тож старе посилання стає недійсним; строк життя додатково обмежує вікно атаки.

**Grant types OAuth 2.0.** Authorization Code + PKCE — для користувачів (публічні клієнти без секрету захищає PKCE); Client Credentials — сервіс-до-сервісу без користувача, тому в токені немає `sub`, лише `client_id` і scopes; Resource Owner Password — застарілий, використаний тут лише для автоматизованих тестів Keycloak.

**Scope і audience.** Scope — що клієнту *дозволено* робити (`catalog.read`), audience (`aud`) — *для кого* токен призначений; сервіс відхиляє токен, випущений для іншого ресурсу.

**RBAC і permission-based.** Ролі грубі («manager»), а код має перевіряти конкретні дії («catalog:update»). Тому ролі відображаються на permissions (матриця), а ендпоінти захищаються permission-політиками: додавання нової ролі не вимагає змін у контролерах.

**UMA / RPT у Keycloak.** Authorization Services зберігають resources, scopes, політики й дозволи. Клієнт обмінює токен користувача на RPT (Requesting Party Token), у який Keycloak вже вписав обчислені права (`authorization.permissions`). Сервіс читає їх локально й не ходить у Keycloak на кожен запит.

**Навіщо Pulumi (IaC).** Конфігурація Keycloak стає кодом: повторювана (один `pulumi up` відтворює realm з нуля), перевірювана (`pulumi preview` показує зміни), версіонована в git і не розходиться з кодом сервісів — матриця прав береться з однієї бібліотеки. Ручні кліки в консолі цього не дають.

## Protocol mappers (Keycloak)

Для клієнтів `swagger` і `postman` Pulumi додає protocol mappers (`ClientFactory.AddUserTokenMappers`): ролі realm потрапляють у access token як multivalued claim `role`, а audience — усі resource servers (`aud`: catalog-api, userskills-api, matching-api, payments-api). Перевірено: токен `manager.user` містить `role=["manager"]` і чотири значення `aud`.
