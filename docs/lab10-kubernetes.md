# Лаб. 10: контрольні питання

Команди й порівняння маніфестів — у розділі «Лаб. 10» кореневого [README](../README.md#лаб-10-розгортання-в-kubernetes-aspir8aspirate-і-ручний-деплой). Виводи `kubectl` — у [evidence](lab10/evidence).

**1. Яку задачу розв'язує Aspir8 (aspirate)? Переваги й недоліки порівняно з ручними маніфестами?**
Перетворює модель AppHost (маніфест Aspire) на Kubernetes-маніфести (kustomize/Helm/compose): збирає й пушить образи, генерує Deployment, Service, ConfigMap, Secret, StatefulSet і шифрує секрети. Плюси: швидко, імена сервісів і адреси `services__<ім'я>__http__0` збігаються з тим, що Aspire давав локально; одне джерело правди. Мінуси (побачені в QPQ): немає probes, одна репліка зі `strategy: Recreate`, JWT-ключ у відкритому ConfigMap, `containerPort: 0` для сервісу з фіксованим портом, не знає нових типів ресурсів Aspire 13 (`annotated.string`), не ініціалізує БД, не працює зі шляхом із пробілами.

**2. Що таке Deployment і чим Service відрізняється від нього?**
Deployment описує бажаний стан застосунку (образ, кількість реплік, стратегію оновлення), стежить через ReplicaSet, щоб працювало задане число подів, і виконує rolling update/відкат. Service — стабільна адреса (ім'я DNS і ClusterIP) і балансування трафіку на поди; сам він поди не створює й не перезапускає.

**3. Як Service знаходить поди? Які бувають типи?**
За `selector` по лейблах подів (`app: catalog-api`); у Endpoints/EndpointSlice потрапляють лише **Ready** поди. Типи: `ClusterIP` (лише всередині кластера, за замовчуванням), `NodePort`, `LoadBalancer`, `ExternalName`, а також headless (`clusterIP: None`).

**4. Liveness і readiness: різниця й реакція Kubernetes.**
Liveness відповідає «процес живий?»: збій → kubelet перезапускає контейнер (тому `/health/live` не перевіряє залежностей). Readiness — «готовий приймати трафік?»: збій → под прибирається з Endpoints Service, але не перезапускається. У демонстрації при вимкненій базі `catalog-api` став `0/1` із `RESTARTS=0`. Startup-проба відкладає liveness/readiness, доки застосунок стартує (міграції EF Core).

**5. ConfigMap і Secret; чому паролі не в ConfigMap?**
ConfigMap — відкриті налаштування, Secret — чутливі значення (рядки підключення, ключі, паролі). Різниця не в шифруванні (Secret за замовчуванням лише Base64), а в доступі: на Secret окремі RBAC-права, його можна шифрувати в etcd, підключати зовнішні сховища (Vault, Key Vault), він не потрапляє у відкриті виводи та інструменти. ConfigMap читають усі, хто має доступ до простору імен, тож пароль там — витік; у QPQ aspirate поклав JWT-ключ саме в ConfigMap, і це довелося б виправляти для production.

**6. Як працює service discovery у Kubernetes?**
Вбудований DNS (CoreDNS) створює запис для кожного Service: `catalog-api` у тому самому просторі імен, `catalog-api.<ns>.svc.cluster.local` — повне ім'я. Клієнт звертається за ім'ям, DNS повертає ClusterIP, kube-proxy розподіляє запити по Ready-подах.

**7. Чому код Gateway не змінюється при переході з Aspire на Kubernetes?**
Gateway читає адреси з конфігурації `services:catalog-api:http:0` (service discovery .NET). Aspire передавав їх змінними `services__catalog-api__http__0`; ConfigMap кладе ті самі змінні, лише значення стає DNS-іменем Service (`http://catalog-api`). Змінився постачальник конфігурації, а не код.

**8. `imagePullPolicy: IfNotPresent` і чому це важливо локально.**
Kubelet тягне образ із реєстру лише тоді, коли його немає на вузлі. Локально зібраний образ (`catalog-api:v1`, завантажений у вузол) не існує в жодному реєстрі, тож `Always` (типове для тегу `latest`) призвело б до `ErrImagePull`.

**9. Шлях запиту від користувача до мікросервісу.**
`curl localhost:8080` → `kubectl port-forward` (тунель через API-сервер до пода/сервісу `gateway`, порт 80 → 8080) → контейнер Gateway (YARP перевіряє JWT, визначає маршрут і кластер `catalog`) → адреса `http://catalog-api` розв'язується DNS у ClusterIP Service → kube-proxy обирає один із Ready-подів `catalog-api` → контейнер на 8080 (повторно перевіряє JWT, читає SQL Server/Redis) → відповідь тим самим шляхом назад.
