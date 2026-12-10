# Політика приватності Diarion / Diarion Privacy Policy

> **Чернетка, зібрана з коду, а не з побажань.** Кожне твердження нижче має відповідник у
> репозиторії, і поруч у дужках названо файл, який його підтверджує — щоб при наступній зміні коду
> було видно, який абзац перестав бути правдою. Дужки прибрати перед публікацією.
>
> **Що лишається зробити власнику:**
> 1. ~~Підставити ім'я розробника, поштову адресу для звернень і дату набуття чинності замість `TODO`.~~
>    Зроблено 2026-09-02: Кугай Вікторія Юріївна, `support@diarion.org`, чинна з 07.09.2026; 2026-09-20 додано рядок про поля профілю (дата народження для вікових воріт), дата чинності відповідно 20.09.2026.
> 2. Викласти обидві мови за постійними URL на `diarion.org` — Apple вимагає URL, не PDF і не текст
>    у застосунку; у App Store Connect адреса задається окремо для кожної локалі.
> 3. ~~Перечитати розділи «Здоров'я» і «Мережа» після рішень по HealthKit і по AI.~~ Обидва рішення
>    ухвалені 2026-08-29: HealthKit прибрано з v1 (розділ «Здоров'я» вилучено разом із ним), ШІ
>    лишається ввімкненим (розділ «Мережа» чинний як є).
> 4. Переписати повністю, коли відвантажиться спека 14 — з нею вперше з'являється передавання тексту
>    записів третій стороні, і жоден абзац нижче тоді не чинний. Фаза A вже в коді, але мережі в ній
>    немає, а екран «ось що піде» недосяжний з інтерфейсу, тож усе нижче поки правда.
> 5. 2026-10-13, спека 15: додано розділ «Підписка й покупки» і рядок у «Мережі», дата чинності
>    13.10.2026. Опублікувати разом із `site/terms.html` **до** подачі збірки з підпискою — і не
>    раніше, ніж підписка справді буде в магазині, бо до того розділ описує те, чого ще немає.
> 6. 2026-10-25: розділ «Мережа» переписано — локальний ШІ прибрано з коду 2026-10-21, завантажень
>    більше немає, застосунок сам до мережі не звертається; у «Підписці» обіцянку користувачам 1.0
>    замінено на безкоштовні місяці (спека 15, поправка). Дата чинності 25.10.2026. На сайті —
>    `site/privacy.html`, `site/en/privacy.html`; там же посилання на App Store.
> 7. 2026-12-10, спека 23 і застосунок для годинника (спека 22): розділ «Здоров'я» переписано (сон
>    і кроки з Apple Health за дозволом, тренування з Apple Watch), у переліку даних з'явились
>    тренування. Опублікувати разом із версією 1.4 і не раніше: до того розділ описує те, чого в
>    магазині ще немає. Дату чинності в трьох місцях (тут і на двох сторінках сайту) поставити на
>    день публікації: зараз там день, коли текст написано.

---

## Українською

**Чинна з:** 10 грудня 2026
**Розробник:** Кугай Вікторія Юріївна (фізична особа)
**Контакт:** support@diarion.org

### Коротко

Diarion не має акаунтів, серверів і синхронізації. Ваш щоденник зберігається на вашому пристрої й
не надсилається ані розробнику, ані будь-кому іншому. Ми не збираємо статистику використання, не
показуємо реклами і не використовуємо жодних аналітичних чи рекламних SDK. Єдине місце поза телефоном,
куди щоденник може потрапити, — ваш власний iCloud, зашифрованим і лише якщо ви це ввімкнули (див.
«iCloud» нижче). До Apple Health застосунок звертається лише з вашого дозволу й лише по те, що ви
дозволили (див. «Здоров'я» нижче).

### Які дані застосунок зберігає

Все перелічене живе **виключно** у сховищі застосунку на вашому пристрої:

- записи щоденника, настрій, рефлексії, нотатки й теги;
- звички, задачі й події планера, бажання, добрі справи, приємні моменти;
- фінансові операції, рахунки, бюджети;
- дані трекера циклу й пов'язані з ним симптоми;
- час сну й самопочуття — так, як ви їх записали самі;
- тренування: зроблені сесії, власні тренування й план; якщо ви дозволили це на Apple Watch, також
  середній пульс і калорії тренування. Застосунок на Apple Watch тримає на годиннику лише потрібне
  для тренування: програми, малюнки вправ і записи тренувань, які ще не дійшли до телефона;
- сон і кроки з Apple Health, лише якщо ви самі ввімкнули це в налаштуваннях (див. «Здоров'я»);
- профіль: ім'я, стать, дата народження (необов'язкова — лише щоб показувати розділи, які мають
  вік: інтимне життя з 18, календар циклу з 14; `Diarion.Core/Services/AgeGate.cs`), вага, зріст;
- налаштування: тема, мова, валюта, PIN, порядок швидкого меню.

База даних зашифрована на диску. Ключ шифрування створюється на вашому пристрої й зберігається в
системному сховищі ключів (Keychain на iOS, Keystore на Android); розробник його не має і отримати
не може (`Diarion.Core/Services/Database/EncryptedLiteDatabaseFactory.cs`,
`Services/SecureStorageKeyProvider.cs`). PIN зберігається як хеш, а не як число
(`Diarion.Core/Services/PinHasher.cs`).

### Куди дані можуть піти — і тільки за вашою дією

- **Резервна копія.** Ви створюєте її самі. Файл шифрується ключем, похідним від **вашої** парольної
  фрази через PBKDF2 — не ключем пристрою, — і відкривається системним вікном «Поділитися», де
  місце призначення обираєте ви (`Diarion.Core/Services/BackupService.cs`). Парольної фрази
  застосунок ніде не зберігає: забули її — резервну копію не відкрити ніким, включно з розробником.
- **Експорт.** JSON, CSV і Markdown формуються локально й так само віддаються вам через «Поділитися»
  (`Diarion.Core/Services/ExportService.cs`).
- **Звіт про збій.** Якщо застосунок аварійно завершився, останній виняток записується у локальний
  файл, і вкладка «Дані» пропонує надіслати або видалити його. Нічого не надсилається автоматично
  (`Diarion.Core/Diagnostics/CrashReporter.cs`).

### Здоров'я

Без вашого дозволу застосунок до Apple Health («Здоров'я») не звертається взагалі. Дозвіл дається
окремо на кожен вид даних, і забрати його можна там само, де його дано.

- **Сон і кроки (iPhone).** У Налаштуваннях → Дані є картка «Apple Health» із двома перемикачами,
  і обидва вимкнені, доки ви їх не ввімкнете. «Сон» дозволяє застосунку прочитати зі «Здоров'я»
  тривалість ваших ночей і час, коли ви заснули й прокинулися, «Кроки» — кількість кроків за
  день. Застосунок записує їх у свою
  зашифровану базу на телефоні, один рядок на день, показує в записі дня й шукає в статистиці
  зв'язок між сном, рухом і настроєм; більше ні для чого. Вимкнули перемикач — застосунок стирає з бази
  все, що прочитав за ним. На iPhone застосунок у «Здоров'я» нічого не записує
  (`Platforms/iOS/IosHealthMetricsSource.cs`, `Diarion.Core/Services/Health/HealthSyncService.cs`).
- **Тренування на Apple Watch.** Якщо ви дозволили це на годиннику, тренування, зроблене з Diarion
  на Apple Watch, записується у «Здоров'я» як тренування й рахується в кільцях Активності. Під
  час нього застосунок читає пульс і активні калорії, які вимірює годинник, показує їх і зберігає
  середній пульс та калорії разом із записом тренування у вашому щоденнику. Без дозволу
  тренування на годиннику йде так само, лише без пульсу, без калорій і без запису у «Здоров'я»
  (`native/watch-app/DiarionWatch/HealthSession.swift`).

Ці дані лежать у базі на вашому телефоні та в тих резервних копіях і експортах, які ви створюєте
самі. У копію для відновлення в iCloud (див. нижче) вони не потрапляють: сон, кроки, пульс і
калорії тренувань застосунок вилучає з неї до того, як вона вирушає в iCloud
(`Diarion.Core/Services/Database/CloudCopyRules.cs`). Дані зі «Здоров'я» не передаються ні
розробнику, ні третім особам і не використовуються для реклами. Між годинником і телефоном запис
тренування передає сама система (WatchConnectivity); серверів Diarion у цьому немає. З Google
Health Connect застосунок не працює.

Час сну, самопочуття й симптоми, які ви вписали руками, лишаються вашими записами в локальній базі.

### Підписка й покупки

Підписку оформлюють і оплачують через App Store. Покупку проводить Apple за своєю політикою
приватності; застосунок не бачить ні способу оплати, ні платіжних даних, ні імені чи адреси вашого
Apple ID.

Від системи застосунок дізнається лише те, що потрібно, щоб відкрити або закрити запис: чи є
активна підписка, до якої дати і чи вона поновиться, а також — щоб відрізнити користувачів першої
версії, які мають безкоштовні місяці, — яку версію застосунку ваш Apple ID завантажив першою
(`Diarion.Core/Services/Store/LegacyAccessDetector.cs`). Ці відомості зберігаються в системному
сховищі ключів на пристрої (`Services/SecureStorageEntitlementStore.cs`), не потрапляють у базу,
резервні копії, експорт чи звіти про збої і нікуди не надсилаються. Умови самої підписки — на
сторінці умов використання (`site/terms.html`).

### Мережа

Застосунок **сам не звертається до мережі**: ні телеметрії, ні перевірки оновлень, ні реклами, ні
завантажень (код завантаження моделей прибрано 2026-10-21; у `Diarion.Core/Services/Ai/` лишились
лише звіти, які нікуди не надсилаються). Жоден ваш запис, жодне слово з щоденника і жоден
ідентифікатор нікуди не передаються.

Єдине мережеве звернення, пов'язане із застосунком, — перевірка й оформлення підписки, і його
виконує сама iOS через App Store; застосунок власних запитів для цього не робить
(`native/ios-storekit/` викликає лише системний StoreKit).

На Android дозвіл `INTERNET` лишається оголошеним із попередніх версій
(`Platforms/Android/AndroidManifest.xml`, коментар там же); нині ним у застосунку ніщо не користується.

Інших мережевих звернень у застосунку немає: ні телеметрії, ні перевірки оновлень, ні реклами.

### iCloud — за вашим вибором

На iPhone застосунок може зберігати копію щоденника у **вашому власному iCloud** (контейнер застосунку
в iCloud Drive), щоб після перевстановлення чи на новому iPhone записи повернулись самі. Це вимкнено,
доки ви не погодитесь: застосунок питає один раз, а перемикач є в Налаштуваннях → Дані. Копія
зашифрована ключем вашого телефона (той самий, що шифрує базу; він живе у Keychain і може переноситись
на ваші інші iPhone через iCloud Keychain) — ні Apple, ні розробник її прочитати не можуть. Передавання
виконує сама iOS; серверів Diarion у цьому немає. Вимкнути можна будь-коли, разом із видаленням копії
з iCloud. Туди ж, за бажанням, можуть іти й автоматичні копії з парольною фразою. Сну й кроків з
Apple Health, пульсу й калорій тренувань у копії для відновлення немає: застосунок вилучає їх до
того, як вона вирушає в iCloud.

### Чого немає

- Немає акаунтів і реєстрації.
- Немає серверів Diarion — надіслати дані нікуди, бо немає куди. Копія в iCloud, якщо ви її ввімкнули, лежить у вашому iCloud, не в нас.
- Немає аналітики, крешлітики, A/B-тестів і рекламних ідентифікаторів.
- Немає передавання даних третім особам і продажу даних.
- Немає відстеження між застосунками (App Tracking Transparency не використовується, бо нічого
  відстежувати).

### Ваші права

Дані у вас на руках, тому права реалізуються діями в застосунку, а не запитом до розробника:
переглянути — відкрити застосунок; отримати копію — «Експорт» або «Резервна копія»; видалити —
видалити застосунок (сховище застосунку зникає разом із ним) або конкретний запис у застосунку. На
Android хмарне резервне копіювання вимкнено на рівні маніфесту (`allowBackup="false"`), тож ваш
щоденник не потрапляє в Google-бекап.

### Діти

Застосунок не призначений для дітей і не збирає жодних даних, а отже не збирає їх і від дітей.

### Зміни політики

Нова редакція публікується за цим самим URL із новою датою набуття чинності. Якщо зміна стосується
передавання даних кудись за межі пристрою, застосунок запитає окрему згоду перед першим таким
передаванням.

### Контакт

support@diarion.org

---

## English

**Effective:** 10 December 2026
**Developer:** Victoria Kuhai (individual)
**Contact:** support@diarion.org

### In short

Diarion has no accounts, no servers and no sync. The one place outside your phone your diary can go
is your own iCloud, encrypted and only if you turned that on (see "iCloud" below). Your diary is stored on your device and is not sent
to the developer or to anyone else. We collect no usage statistics, show no ads, and bundle no
analytics or advertising SDKs. The app touches Apple Health only with your permission and only for
what you allowed (see "Health" below).

### What the app stores

All of the following lives **only** in the app's storage on your device:

- diary entries, mood, reflections, notes and tags;
- habits, tasks and planner events, wishlist, good deeds, happy moments;
- financial transactions, accounts, budgets;
- cycle tracker data and its symptoms;
- sleep times and how you felt, exactly as you typed them;
- workouts: sessions you did, workouts you built and your plan; if you allowed it on Apple Watch,
  also the average heart rate and calories of a workout. The Apple Watch app keeps on the watch
  only what a workout needs: the programs, the pictures of the exercises and the records of
  workouts that have not reached the phone yet;
- sleep and steps from Apple Health, only if you turned that on yourself in the settings (see
  "Health");
- profile: name, gender, date of birth (optional — used only to show the sections that have an
  age: intimate life from 18, the cycle calendar from 14; `Diarion.Core/Services/AgeGate.cs`), weight, height;
- settings: theme, language, currency, PIN, quick-menu order.

The database is encrypted on disk. The encryption key is generated on your device and held in the
system keystore (Keychain on iOS, Keystore on Android); the developer does not have it and cannot
obtain it. The PIN is stored as a hash, not as a number.

### Where data can go — and only if you send it

- **Backup.** You create it. The file is encrypted with a key derived from **your** passphrase via
  PBKDF2 — not with the device key — and handed to the system share sheet, where you pick the
  destination. The app never stores the passphrase: lose it and nobody can open the backup, the
  developer included.
- **Export.** JSON, CSV and Markdown are produced locally and handed to you the same way.
- **Crash report.** If the app crashed, the last exception is written to a local file and the Data
  tab offers to send or delete it. Nothing is sent automatically.

### Health

Without your permission the app does not touch Apple Health at all. Permission is given separately
for each kind of data, and you can take it back in the same place you gave it.

- **Sleep and steps (iPhone).** In Settings → Data there is an "Apple Health" card with two
  switches, both off until you turn them on. "Sleep" lets the app read the length of your nights
  and the times you fell asleep and woke up from Health, "Steps" the number of steps in a day. The app writes them into its encrypted
  database on the phone, one row per day, shows them in the day's entry and looks in Statistics
  for a link between sleep, movement and mood, and nothing else. Turn a switch off and the app deletes everything it
  read under it. On iPhone the app writes nothing to Health.
- **Workouts on Apple Watch.** If you allowed it on the watch, a workout you do with Diarion on
  Apple Watch is saved to Health as a workout and counts in your Activity rings. During it the app
  reads the heart rate and active calories the watch measures, shows them, and keeps the average
  heart rate and the calories with the workout's record in your diary. Without permission the
  workout runs the same way, only with no heart rate, no calories and nothing saved to Health.

This data sits in the database on your phone and in the backups and exports you make yourself. It
does not go into the iCloud recovery copy (see below): the app removes sleep, steps, and the heart
rate and calories of workouts from that copy before it leaves for iCloud. Health data is not passed
to the developer or to any third party and is not used for advertising. Between the watch and the
phone the workout's record is carried by the system itself (WatchConnectivity); no Diarion server
is involved. The app does not work with Google Health Connect.

Sleep times, how you felt and any symptoms you typed yourself remain your own entries in the local
database.

### Subscription and purchases

The subscription is bought and paid for through the App Store. Apple processes the purchase under
its own privacy policy; the app sees neither your payment method nor your payment details, nor the
name or address of your Apple ID.

From the system the app learns only what it needs to open or close writing: whether there is an
active subscription, until when, and whether it will renew — and, to tell apart first-version
users, who have free months, which version of the app your Apple ID downloaded first. This is kept in the
system keychain on the device, never enters the database, backups, exports or crash reports, and is
sent nowhere. The terms of the subscription itself are on the terms of use page.

### Network

The app **makes no network requests of its own**: no telemetry, no update checks, no ads, no
downloads. None of your entries, no diary text and no identifier are transmitted anywhere.

The one network connection connected with the app is checking and buying the subscription, and iOS
itself makes it through the App Store; the app makes no requests of its own for it.

On Android the internet permission remains declared from earlier versions, which could download a
language model; nothing in the app uses it now.

There are no other network calls: no telemetry, no update checks, no ads.

### iCloud — your choice

On iPhone the app can keep a copy of your diary in **your own iCloud** (the app's container in iCloud
Drive), so that your entries come back by themselves after a reinstall or on a new iPhone. It is off
until you agree: the app asks once, and the switch is in Settings → Data. The copy is encrypted with
your phone's key (the same key that encrypts the database; it lives in the Keychain and can travel to
your other iPhones through iCloud Keychain) — neither Apple nor the developer can read it. iOS itself
does the transfer; no Diarion server is involved. You can turn it off at any time and delete the copy
from iCloud. The automatic passphrase-protected backups can go to the same place if you choose.
The recovery copy holds no sleep or steps from Apple Health and no workout heart rate or calories:
the app removes them before the copy leaves for iCloud.

### What there isn't

- No accounts, no registration.
- No Diarion servers — data cannot be sent anywhere because there is nowhere to send it. The iCloud copy, if you turned it on, sits in your iCloud, not with us.
- No analytics, crash analytics, A/B tests or advertising identifiers.
- No sharing with or selling to third parties.
- No cross-app tracking (App Tracking Transparency is not used, because there is nothing to track).

### Your rights

The data is in your hands, so the rights are exercised in the app rather than by writing to the
developer: to view it, open the app; to obtain a copy, use Export or Backup; to delete it, delete
the app (its storage goes with it) or delete the individual entry. On Android, cloud backup is
disabled in the manifest (`allowBackup="false"`), so your diary does not end up in a Google backup.

### Children

The app is not directed at children and collects no data, therefore it collects none from children.

### Changes

A new version is published at this same URL with a new effective date. If a change involves sending
data off the device, the app will ask for separate consent before the first such transmission.

### Contact

support@diarion.org
