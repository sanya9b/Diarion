# Реліз 1.4 — що лишилось до App Store

> Складено 2026-12-12 після збірки 77. Один файл на весь випуск: стан, розвилка з Plus, хто що
> робить і в якому порядку, готові тексти для сторінки в магазині й для рев'ю. Тексти нижче
> відповідають збірці 77 (Plus вимкнено); що в них міняється з Plus, сказано в розділі 2.
>
> **Того ж вечора, за словом власника («даю дозвіл на ці дії»):** запис 1.4 в App Store Connect
> створено (Prepare for Submission), у нього записано тексти обома мовами й нотатки для рев'ю,
> прикріплено збірку 77, завантажено по шість знімків Apple Watch на мову. На рев'ю нічого не
> подано. Кроки 3 і 4 таблиці зроблено; розділ 1 лишається знімком стану до цього.

## 1. Стан до підготовки

Перевірено читанням App Store Connect через API 2026-12-12, до першого запису:

- У продажу 1.3 (збірка 30). **Запису версії 1.4 ще немає.**
- Збірки 72–77 версії 1.4 оброблені (VALID). Остання — 77 з `feature/settings-autosave`
  (`96ab984d`), зібрана з `widgets=true cloud=false watch=true`.
- Підписки: одна група, три продукти Base, усі схвалені. **Продуктів Plus немає.**
- Сторінка 1.3: дев'ять знімків iPhone і одне відео на кожен розмір, обома мовами. **Знімків
  Apple Watch немає**, а для застосунку з годинниковою частиною Apple їх вимагає (розділ 5).
- Віковий рейтинг: у анкеті пункт «Health or Wellness Topics» має відповідь «Ні» (розділ 3, крок 5).

У коді: `feature/workouts` = `feature/settings-autosave` = `5a2e30de`, номер наступної збірки 78.
`develop` (1.3) цілком міститься в цій гілці, тож зливається перемотуванням. `main` відстає і
віддає сайт: у гілці чекають публікації лише дві сторінки політики приватності (uk, en) з
розділом про «Здоров'я».

## 2. Розвилка: Plus у 1.4 чи після

Зараз `WorkoutAccessPolicy.Current.PlusRequired` хибне: тренування запускає кожен, хто може
писати (Base, пробні дні, безкоштовні місяці користувача 1.0). Спека 22 каже, що правило
«вмикається у випуску, що має продукти», а збірки TestFlight відкриті лише тому, що купити ще
нічого.

**Варіант A — Plus виходить разом із 1.4 (так записано в спеці).**
1. Власник створює три продукти Plus: [`subscription-setup.md`](subscription-setup.md), розділ 11
   (ідентифікатори, ранги, назви, ціни $4.99 / $11.99 / $29.99, три пробні дні, знімок для рев'ю).
2. Розробник вмикає правило, додає продукти Plus у `Diarion.storekit`, збирає 78.
3. Власник купує Plus у пісочниці на своєму телефоні й дивиться екран Plus: його ще ніхто не
   бачив на телефоні, бо з вимкненим правилом він не відкривається. Не перевірено також
   англійську, темні теми, великий шрифт і те, що читач екрана називає позначку «Plus».
4. У текстах міняється абзац «ПІДПИСКА» (нижче) і розділ про покупки в нотатках для рев'ю;
   нотатки дописуються на збірці 78, коли екран Plus побачено.
5. Під час подачі власник сам тисне **Add for Review** на трьох продуктах Plus: API цього не вміє.

Що треба знати: пробні дні Apple дає один раз на групу підписок. Хто вже мав пробні дні Base,
пробних днів Plus не отримає, тому в тексті стоїть «якщо ви ще не мали підписки Diarion».

Абзац «ПІДПИСКА» для варіанта A, українською:

```
Писати в Diarion можна з підпискою Diarion Base. Diarion Plus — це все з Base і тренування: готові тренування, плани й власні тренування; «Класичне коло» відкрите і з Base. Обидві підписки — на місяць, на три місяці або на рік; перші 3 дні безкоштовно, якщо ви ще не мали підписки Diarion. Ціна показується в застосунку перед оформленням; для української вітрини App Store показує її в доларах США. Підписка поновлюється автоматично, якщо не вимкнути автопоновлення щонайменше за 24 години до кінця періоду, — у налаштуваннях Apple ID. Коли підписка закінчується, усе написане лишається доступним для читання, резервної копії та експорту.

Якщо ви встановили Diarion 1.0, перші три місяці після оновлення все, що входить у Base, лишається для вас безкоштовним.
```

English:

```
Writing in Diarion takes a Diarion Base subscription. Diarion Plus is everything in Base plus the workouts: the ready workouts, the plans and your own workouts; "Classic circuit" is open with Base too. Both come monthly, every three months or yearly; the first 3 days are free if you have not had a Diarion subscription before. The price is shown in the app before you subscribe. The subscription renews automatically unless auto-renew is turned off at least 24 hours before the end of the period, in your Apple ID settings. When a subscription ends, everything you wrote stays available to read, back up and export.

If you installed Diarion 1.0, everything in Base stays free for you for the first three months after the update.
```

**Варіант B — 1.4 без Plus, як у збірці 77.** Нічого створювати не треба, іде збірка 77 (або 78
з виправленнями після перевірки), тексти нижче як є. Ціна: усі, хто має Base, отримують
тренування цілком, і коли Plus з'явиться, у них це доведеться забрати.

Рекомендація розробника: A. Забирати в людей те, чим вони вже користуються, гірше, ніж вийти на
день-два пізніше. Рішення за власником.

## 3. Порядок: хто що робить

| # | Хто | Що | Тримає подачу |
|---|---|---|---|
| 1 | Власник | Пройти збірку 77 на iPhone і на годиннику (список у розділі 4) | так |
| 2 | Власник | Сказати: Plus у 1.4 чи після (розділ 2). Якщо в 1.4 — створити три продукти Plus | так |
| 3 | Розробник | **Зроблено 2026-12-12.** Цей файл і вхід `device` у `swift-watch.yml` закомічено (`6d061931`, `15ff63ab`), екрани годинника знято на Series 12 46 мм (запуск 49018876950, 416×496) | — |
| 4 | Розробник | **Зроблено 2026-12-12.** Запис 1.4 створено, тексти обома мовами й нотатки записано, збірку 77 прикріплено, знімки годинника завантажено й оброблено; усе перечитано з сервера й збігається з файлами. Якщо на рев'ю піде 78, збірку у версії перечепити | — |
| 5 | Власник | App Store Connect → App Privacy: перечитати відповіді (дані «Здоров'я» лишаються на пристрої, тож «Data Not Collected» має лишитись правдою). App Information → Age Rating: пункт «Health or Wellness Topics» зараз «Ні»; з тренуваннями, сном і кроками чесна відповідь, імовірно, «Так» | так |
| 6 | Розробник | Виправлення після кроку 1; якщо є вони або Plus — збірка 78 і вона ж іде на рев'ю | якщо є що виправляти |
| 7 | Розробник (слово власника є, виконується перед самою подачею) | `develop` перемотати на `feature/workouts`, злити в `main`: сайт сам опублікує політику приватності з розділом про «Здоров'я». Перед цим поставити в ній дату публікації замість «10 грудня 2026». Рев'ю читає політику за посиланням, тож це робиться до подачі | так |
| 8 | Власник | Сторінка 1.4 → Add for Review → Submit. З Plus — ще й Add for Review на трьох продуктах | так |

Не тримає подачу, але лишається відкритим: SMS для статусу торговця (DSA, вітрини ЄС); контейнер
iCloud (збірки йдуть із `cloud=false`, як і 1.3); нові знімки iPhone з тренуваннями (розділ 5).

## 4. Що пройти на пристроях перед подачею

Опис у магазині й нотатки для рев'ю обіцяють саме це, і нічого з цього розробник на iPhone чи на
зап'ястку не бачив.

**iPhone, збірка 77**
- «Тренування» на головному екрані → «Класичне коло» → «Почати»: фігура рухається, голос називає
  вправи й рахує, сесію можна поставити на паузу й завершити.
- Після завершення: тренування стоїть у записі дня, звичка «Фізична активність» відмічена сама.
- Під час сесії: картка на заблокованому екрані (Live Activity).
- Віджет тренувань на головному екрані телефона.
- План: вибрати мету й тривалість, побачити «сьогодні за планом»; нагадування в дні плану (вмикається в налаштуваннях тренувань).
- Власне тренування: зібрати з бібліотеки й запустити.
- Налаштування → Дані → «Apple Health»: увімкнути «Сон» і «Кроки» (екран з однією кнопкою
  «Далі», потім системний запит). У записі дня з'являються ніч і кроки; числа збігаються із
  застосунком «Здоров'я»; вимкнений перемикач прибирає їх (спека 23: AC2, AC4, AC5, AC7).
- Налаштування без кнопки «Зберегти»: зміна діє одразу й переживає перезапуск; нагадування
  просить дозвіл і повертає перемикач, якщо відмовити.
- Плитку на головному екрані можна перетягнути (збірка 75).

**Apple Watch**
- Перший старт тренування: екран згоди з кнопкою «Далі», потім системний запит «Здоров'я».
- У сесії: фігура рухається плавно, видно пульс; на притемненому екрані відлік цифрами.
- Після сесії: тренування є у «Фітнесі» й у кільцях, а запис приходить у щоденник на телефоні.
- Тренування без телефона поруч.
- Ускладнення на циферблаті відкриває застосунок.

Відкриті питання спек цей випуск не тримають: зроблено так, як описано в політиці приватності й
у нотатках. Якщо щось із цього має бути інакше, сказати треба до подачі, бо це вже слова політики:
телефон у «Здоров'я» нічого не пише (спека 22, питання 3); вимкнений перемикач стирає прочитане;
сон і кроки потрапляють у копії та JSON-експорт, які людина робить сама (спека 23, відкриті питання).

## 5. Знімки екрана

**Apple Watch — обов'язково.** Apple: «Required for Apple Watch apps», від одного до десяти, один
розмір на всі мови. Приймаються 422×514, 410×502, 416×496, 396×484, 368×448. CI знімав на
найменшому симуляторі (40 мм, 324×394), якого серед них немає. `watch-screens.sh` уміє
`WATCH_DEVICE`; у `swift-watch.yml` додано вхід `device`:

```
gh workflow run swift-watch.yml --ref feature/settings-autosave -f device=46mm
```

У версію 1.4 завантажено шість кадрів на мову, у такому порядку: вправа з фігурою, планка, вправа
з пульсом, відпочинок, список тренувань, екран старту (`pick_watch_shots.py` у
`D:\WORK\tmp\release-14` відбирає їх з артефакту й перевіряє розмір). Підсумок не взято: у кадрі CI
там «0:00 · 0 з 12». Власникові лишається глянути на добірку на сторінці версії й сказати, якщо
якийсь кадр зайвий чи порядок не той.

**iPhone — за бажанням.** Дев'ять знімків 1.3 перейдуть у 1.4 самі. Тренувань на них немає, а
знімки міняються лише разом із версією, тож якщо сторінка має показувати головну новину випуску,
два кадри з тренуванням треба додати до подачі. Робляться тим самим композитором, що й набір 1.3.

## 6. Тексти для сторінки 1.4

Лежать окремими файлами в `D:\WORK\tmp\release-14\texts` (звідти їх бере `asc_v14.py`); тут вони
для читання й правок. Назва й підзаголовок не міняються. Довжини перевірено: опис до 4000,
промо до 170, ключові слова до 100.

### Опис, українська (3089 знаків)

```
Один щоденник для всього.

Diarion — застосунок для щоденних записів, а тепер і для руху: коротке тренування вдома лягає в той самий день, що й настрій, сон і звички. Без реєстрації, без аналітики, без реклами: усе, що ви напишете, лежить у зашифрованій базі на вашому телефоні.

ЩО ВСЕРЕДИНІ

• Щоденний запис — текст, настрій, сон, самопочуття, їжа й підказка для роздумів, коли не знаєте, з чого почати
• Звички — позначки, серії й прогрес до тижневої цілі
• Планер — задачі на день із нагадуваннями
• Нотатки з форматуванням
• Фінанси — витрати за категоріями й діаграма під списком
• Дошка — настрій, звички й записи за місяць на одному екрані
• Ще: читання, добрі справи, щасливі моменти, список бажань, календар циклу
• Що з цього бачити — обираєте ви: зайве вимикається в перший запуск і будь-коли в налаштуваннях

ТРЕНУВАННЯ ВДОМА

• 22 готові тренування без інвентарю: усе тіло, кор, прес, сідниці, кардіо, інтервали
• Тривимірна фігура показує кожну вправу, голос називає наступну й веде відлік
• Три рівні — початківець, середній, просунутий: ті самі вправи в іншому темпі
• Плани на місяць, два чи три: загальний, спалювання жиру, прес, пружні сідниці
• Бібліотека з 89 вправ і власні тренування з них
• Серія, досягнення й віджет
• Завершене тренування стає записом дня, а статистика показує, як рух пов'язаний із настроєм

APPLE WATCH І APPLE HEALTH

• Тренування запускається з годинника, телефон поруч не потрібен: фігура й відлік на зап'ястку
• За вашим дозволом годинник показує пульс, а тренування записується у «Здоров'я» й рахується в кільцях Активності
• За вашим дозволом Diarion читає сон і кроки з Apple Health, показує їх у записі дня й шукає, як вони пов'язані з настроєм
• Кожен дозвіл окремий, і без нього застосунок до «Здоров'я» не звертається. Ці дані лишаються на вашому пристрої

ПРИВАТНІСТЬ - СИЛЬНА СТОРОНА

• База зашифрована на диску, ключ створюється на вашому пристрої
• Замок на вході — Face ID або відбиток
• Резервна копія шифрується паролем, який знаєте тільки ви
• Експорт у JSON, CSV і Markdown — ваші записи ваші, і виносяться звідси в один дотик

ЩО ЙДЕ В МЕРЕЖУ

Записи застосунок нікуди не надсилає; телеметрії, реклами й перевірки оновлень у ньому немає. Єдине звернення до мережі — оформлення й перевірка підписки, і його виконує сама iOS через App Store.

ПІДПИСКА

Писати в Diarion і запускати тренування можна з підпискою Diarion Base — на місяць, на три місяці або на рік, перші 3 дні безкоштовно. Ціна показується в застосунку перед оформленням; для української вітрини App Store показує її в доларах США. Підписка поновлюється автоматично, якщо не вимкнути автопоновлення щонайменше за 24 години до кінця періоду, — у налаштуваннях Apple ID. Коли підписка закінчується, усе написане лишається доступним для читання, резервної копії та експорту.

Якщо ви встановили Diarion 1.0, перші три місяці після оновлення все лишається для вас безкоштовним.

Умови використання: https://diarion.org/terms
Політика приватності: https://diarion.org/privacy

Три теми оформлення, українська та англійська, щоденне нагадування у зручний вам час.
```

### Description, English (3147 characters)

```
One diary for everything.

Diarion is an app for daily entries, and now for movement too: a short workout at home lands in the same day as your mood, sleep and habits. No sign-up, no analytics, no ads: everything you write sits in an encrypted database on your phone.

WHAT IS INSIDE

• A daily entry — text, mood, sleep, how you feel, food, and a prompt for when you do not know where to start
• Habits — check-offs, streaks and progress towards a weekly target
• Planner — the day's tasks, with reminders
• Notes, with formatting
• Finances — spending by category, with a chart under the list
• Dashboard — a month of mood, habits and entries on one screen
• Also: reading, good deeds, happy moments, a wishlist, a cycle calendar
• You choose what to see: anything you do not need switches off on first launch, or later in settings

WORKOUTS AT HOME

• 22 ready workouts with no equipment: full body, core, abs, glutes, cardio, intervals
• A 3D figure shows every exercise; a voice names the next one and counts you down
• Three levels — beginner, intermediate, advanced: the same exercises at a different pace
• Plans for one, two or three months: general, fat burning, abs, firm glutes
• A library of 89 exercises, and your own workouts built from it
• A streak, achievements and a widget
• A finished workout becomes part of the day, and statistics show how movement goes with your mood

APPLE WATCH AND APPLE HEALTH

• Start a workout from the watch, with the phone left behind: the figure and the countdown on your wrist
• With your permission, the watch shows your heart rate, and the workout is saved to Health and counts in your Activity rings
• With your permission, Diarion reads sleep and steps from Apple Health, shows them in your day and looks for how they relate to your mood
• Each permission is separate, and without it the app does not touch Health. This data stays on your device

PRIVACY IS THE STRONG SIDE

• The database is encrypted on disk; the key is generated on your device
• A lock on the way in — Face ID or fingerprint
• Backups are encrypted with a passphrase only you know
• Export to JSON, CSV and Markdown — your entries are yours, and they leave in one tap

WHAT GOES OVER THE NETWORK

The app does not send your entries anywhere; it has no telemetry, no ads and no update checks. The one connection is buying and checking the subscription, and iOS makes it through the App Store.

SUBSCRIPTION

Writing in Diarion and starting a workout take a Diarion Base subscription — monthly, every three months or yearly, with the first 3 days free. The price is shown in the app before you subscribe. The subscription renews automatically unless auto-renew is turned off at least 24 hours before the end of the period, in your Apple ID settings. When a subscription ends, everything you wrote stays available to read, back up and export.

If you installed Diarion 1.0, everything stays free for you for the first three months after the update.

Terms of Use: https://diarion.org/en/terms
Privacy Policy: https://diarion.org/en/privacy

Three themes, Ukrainian and English, and a daily reminder at a time that suits you.
```

### «Що нового», українська

```
Один щоденник для всього — тепер і для руху:
• тренування вдома без інвентарю: 22 готові тренування, 89 вправ, три рівні; тривимірна фігура показує рух, голос веде відлік
• плани на місяць, два чи три: загальний, спалювання жиру, прес, пружні сідниці
• власні тренування з бібліотеки вправ, серія, досягнення й віджет
• застосунок для Apple Watch: тренування запускається з годинника, з пульсом і записом у «Здоров'я»
• сон і кроки з Apple Health у записі дня й у статистиці — лише за вашим дозволом
• завершене тренування стає записом дня й само відмічає звичку «Фізична активність»
• налаштування без кнопки «Зберегти»: кожна зміна діє одразу, а під кожним перемикачем написано, що він робить
```

### What's New, English

```
One diary for everything — now for movement too:
• workouts at home with no equipment: 22 ready workouts, 89 exercises, three levels; a 3D figure shows the move and a voice counts you down
• plans for one, two or three months: general, fat burning, abs, firm glutes
• your own workouts built from the exercise library, a streak, achievements and a widget
• an Apple Watch app: start a workout from the watch, with your heart rate and a record in Health
• sleep and steps from Apple Health in your day and in statistics — only with your permission
• a finished workout becomes part of the day and ticks the "Physical Activity" habit by itself
• settings without a Save button: every change applies at once, and every switch says what it does
```

### Промо-текст

```
Один щоденник для всього: настрій, звички, планер, нотатки, фінанси, а тепер і тренування вдома з Apple Watch. Записуй. Накопичуй. Аналізуй.
```

```
One diary for everything: mood, habits, planner, notes, finances, and now home workouts with Apple Watch. Record. Accumulate. Analyse.
```

### Ключові слова (пропозиція: місце для «тренування, вправи, фітнес» звільнено за рахунок «приватно, шифрування, читання, мрії» та «private, offline, encrypted, books»)

```
настрій,звички,планер,нотатки,трекер,журнал,рефлексія,фінанси,сон,тренування,вправи,фітнес,зарядка
```

```
mood,habits,planner,notes,journal,tracker,reflection,finance,sleep,workout,home,fitness,exercise
```

## 7. Нотатки для рев'ю (поле Notes, 3946 знаків із 4000)

Замінюють чинний текст цілком. Чинний починається з «WHAT IS NEW IN 1.2», називає кнопку пейволу
«Later» (у застосунку вона «Not now») і шлях до віджетів «Settings > Profile > Privacy» (тепер
«Settings > Data»). Про iCloud тут немає нічого, бо збірка йде з `cloud=false`. Розділ про
HealthKit — стислий текст із [`app-review-notes.md`](app-review-notes.md) §12.

```
WHAT IS NEW IN 1.4: HOME WORKOUTS, AN APPLE WATCH APP, APPLE HEALTH
Workouts (iPhone): the "Workouts" icon in the quick menu at the top of the home screen. Bodyweight workouts. A bundled 3D figure drawn on the device shows each exercise, bundled voice recordings count it down; no network. Also plans, a library, own workouts, a widget and a Live Activity (local updates, no push). A finished workout is stored in the local diary. Starting a workout needs the same "Diarion Base" subscription as writing; this version adds no new purchase.

Apple Watch app (watchOS 10+, companion): pick a workout on the watch and tap Start. It runs with the phone away and passes the record to the phone later. Background modes: workout-processing, and audio for the haptic and sound signals at exercise changes.

APPLE HEALTH. HealthKit is used in two places, each behind its own consent, and nowhere else:
1. iPhone: Settings > Data > "Apple Health", switches Sleep and Steps, both off by default. Turning one on shows a short explanation (one Continue button), then the system sheet for that data type, read only. The app keeps one row per day in its encrypted local database (time asleep, when the night began and ended, step count), shows it on the day screen (Sleep block; a Steps row in the Health block) and uses it in Statistics to look for links between sleep, steps and mood. Turning a switch off deletes those rows. The iPhone app writes nothing to Health.
2. Apple Watch: asked before the first workout (one Continue button, then the system sheet). The workout runs as a workout session and is saved to Health (functional strength training), so it counts in the Activity rings. During it the app reads heart rate and active energy to show them, and keeps the average heart rate and the calories with the workout's record in the diary. Without permission the workout runs the same, with no heart rate, no calories and nothing saved to Health.
Health data stays on the user's devices: it is not sent to the developer or any third party and is not used for advertising or marketing.

To test on iPhone: Settings > Data > "Apple Health" > Sleep on > Continue > allow; the home screen then shows the night's start, end and length in its Sleep block. Workouts > "Classic circuit" > Start. On Apple Watch: open Diarion, pick a workout, Start, Continue, allow Health; the heart rate shows during the session and the workout appears in Fitness afterwards.

SUBSCRIPTION (unchanged since 1.2)
Writing requires the "Diarion Base" auto-renewable subscription: diarion.base.monthly, .quarterly, .yearly, each with a 3-day free trial. StoreKit 2, no billing SDK, no server. The paywall appears once after onboarding, with prices, trial terms, the auto-renewal notice, Restore Purchases and links to the Terms of Use and the Privacy Policy. "Not now" closes it and leaves the app read-only, not locked: everything can be read, backed up and exported; an attempt to write or to start a workout opens the paywall again. Settings > Data > Subscription shows the state. Users of version 1.0 write free for 90 days after their first launch of 1.2; in the sandbox a fresh install always gets the regular paywall path.

GENERAL
No account, no sign-in, no demo credentials: all data is created and stored on the device. An optional PIN is kept only as a hash and cannot be recovered. The app makes no network requests of its own (no telemetry, ads, analytics or third-party SDKs); the only network activity is the App Store purchase flow, done by iOS. Widgets read a small JSON snapshot from the App Group container; Settings > Data > "Home-screen widgets" sets what they show. Cycle tracking is a personal log and forecast from dates the user enters: not a medical device, not for contraception. Neither it nor the workouts are medical advice. The "Intimate life" row (18+) and the cycle calendar (14+) appear only after a date of birth is entered in Settings > Profile.
```

## 8. Чим це записується в App Store Connect

`D:\WORK\tmp\release-14\asc_v14.py <тека текстів> --build 77 [--watch <тека знімків>] [--go]`.
Без `--go` лише читає й друкує, що зробив би. З `--go`: створює запис 1.4, пише тексти, прикріплює
збірку, пише нотатки (контакт бере із запису 1.3), завантажує знімки годинника. На рев'ю не подає.
Запускати з `--go` лише після прямого слова власника. Повторний запуск безпечний: що вже збігається
з файлами, він не чіпає; так після правки тексту у файлі в App Store Connect піде лише ця правка.
