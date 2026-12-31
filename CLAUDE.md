# CLAUDE.md

Guidance for Claude Code in this repo. Human-facing overview: [README.md](README.md); ops details: [deploy/README.md](deploy/README.md).

## Project
HRMS payroll system: `hrms-ui/` (Angular, prod build `npm run build:prod`), `HrmsApi/` (.NET 8, EF Core;
PostgreSQL in deployment, SQL Server locally). The test project `HrmsApi/HrmsApi.Tests` sits inside the API folder
and is excluded from the API csproj.
`hrms_mobile/` is the Flutter app "Mars HRMS" (`com.marstech.hrms`; Riverpod, Dio, go_router) — employee and admin
screens — calling the same API; it is not part of the server deploy (excluded in `.dockerignore`). Server: debug =
`http://10.0.2.2:64559/api` (local API from the emulator), `--dart-define=API_BASE_URL=...` fixes one, release builds ask
for the company code → `https://<code>.marshrms.com/api`. Release/Play Store and Firebase steps: `hrms_mobile/README.md`.
Flutter SDK on this PC is not on PATH: `C:\Users\HP\Downloads\flutter_windows_3.50.0-stable\flutter\bin\flutter.bat`.
When an API response changes, update the matching model in `hrms_mobile/lib/features/*/data/`.
Mobile India (from `companyCountryProvider`): payroll names via `StatLabels.current`, school dates via `Fmt.utcOffsetMinutes`,
Marks & Results (`school/presentation/exams_screen.dart`), Fees → Fee collection (`fee_collection_screen.dart`), Students list →
student page (`student_screen.dart`; new child's admission no. is a read-only preview from `admission/next-number`); set-up
pages (fee structure, exams/date sheet, admission, TC) stay web-only. Never commit keystores,
`key.properties` (upload key is in `%USERPROFILE%\.android-keys\`) or `google-services.json`.
Auth: login/refresh return an access token + rotating refresh token (`/api/auth/refresh`, one `UserSessions` row per browser /
phone, many at once; its id is the token's `sid`, checked on every request; logout ends only its own row, a password reset / set by an admin ends all,
changing your own password ends the others — `Services/LoginSessions.cs`). Push: `DeviceTokens` + `PushService` (FCM), off
until `FIREBASE_CREDENTIALS_JSON` is set in the server `.env` files.

## Branches and releases (the user's chosen process — keep it)
- **Never commit or push to `main`.** It's protected by GitHub ruleset `protect-main` (PR required, no force push).
- Work on **`uat`** (or a feature branch merged into `uat`). Every push to `uat` auto-deploys to UAT.
- Production releases happen only when the **user** merges a Pull Request `uat → main` on GitHub
  (https://github.com/Mohanreddy88/mars-tech/compare/main...uat). Don't merge PRs for the user unless asked.
- End commit messages with the attribution line required by the session.

## Deployment (Hostinger VPS KVM 4 191.215.51.216, Ubuntu 26.04, `ssh root@191.215.51.216`)
- Prod: `/opt/hrms` on `main`, compose project `hrms` (`deploy/docker-compose.yml` + `deploy/.env`):
  services `db` (Postgres 16), `app` (nginx + Angular + API), `caddy` (HTTPS for all domains).
- UAT: `/opt/hrms-uat` on `uat`, compose project `hrms-uat` (`deploy/docker-compose.uat.yml` + `deploy/.env.uat`),
  own DB `hrms_uat`; reached by prod Caddy over external docker network `web` (alias `uat-app`).
- Domains (option B, both serve the same apps): `marstech.tech`, `marshrms.com`, their `www.` (redirect), `uat.`,
  and wildcards `*.` / `*.uat.` for company addresses + `admin.` portal (Caddy on-demand TLS).
- Public website: static files in `website/` (no build), copied into the app image and served by the app's nginx for
  host `marshrms.com` / `uat.marshrms.com` (first server block in `deploy/nginx.conf`); `/api/` still reaches the API
  (contact form `POST /api/public/contact`), old app paths redirect to `demo.<host>`. The demo company's address is
  `demo.marshrms.com` (`TenancyOptions.UrlFor`); `marstech.tech` bare still opens the app. WhatsApp number: `website/assets/js/site.js`.
  Routing lives in `deploy/Caddyfile`; validate before releasing:
  `docker run --rm -v "$PWD/Caddyfile:/etc/caddy/Caddyfile:ro" caddy:2-alpine caddy validate --config /etc/caddy/Caddyfile --adapter caddyfile`
- Auto-deploy: root crontab runs `/opt/hrms/deploy/auto-deploy.sh uat|prod` every 2 min; it polls `origin/uat` /
  `origin/main`, runs `deploy-uat.sh` / `deploy.sh` (prod runs `backup.sh` first). Logs:
  `/var/log/hrms-uat-deploy.log`, `/var/log/hrms-prod-deploy.log`. Failed commits aren't retried until a newer push.
- `deploy.sh` recreates Caddy when the Caddyfile changed — but a release that changes `deploy.sh` itself runs the
  old copy, so recreate Caddy manually in that case (`docker compose up -d --no-deps --force-recreate caddy`).
- Backups: nightly 02:30 + pre-release, `/opt/hrms-backups`, 14 days — every database dumped separately
  (UAT too, files prefixed `uat-`; a UAT failure only logs a WARNING and never blocks a prod release).
- Email: Hostinger SMTP (`smtp.hostinger.com:587`, `support@marstech.tech`) set via `SMTP_*` in the server `.env` files.
  Email links use `FrontendUrl` (env `FRONTEND_URL`, defaults https://marshrms.com / https://uat.marshrms.com).
- Server git clones use `core.fileMode=false` (scripts are chmod +x'd on the server).

## API access rules
Logins are `Admin` or `Employee` (also legacy `User`). Every endpoint that manages company data must carry
`[Authorize(Roles = "Admin")]` (approvals may use `UserAccess.Approvers`); `[Authorize]` alone lets any employee in.
Employee self-service goes through `/api/selfservice/*`; elsewhere check ownership with `UserAccess`
(`CurrentEmployeeIdAsync`, `CanAccessEmployeeAsync`) and never trust an `employeeId` sent by a non-admin client.
School features (per company, `CompanySettings.SchoolFeaturesEnabled`, endpoints carry `[RequiresSchoolFeatures]`):
classes, children, parents, announcements, parent ↔ teacher/office conversations (many per child, each with a subject;
parents or staff start them, staff close them, a reply reopens), attendance (check-in/out, parents'
absence/pickup notes), daily reports with photos, monthly fees (invoices, sibling discount, receipts, parents'
"I've paid" claims confirmed by the office), advert-style banners on the parent home (School → Banners, `BannersController`; button opens a parent page key or an https:// address; headline optional with a picture, no headline and text = the whole picture is shown). School dates use the company's country time (`SchoolClock`, set per request by `SchoolClockMiddleware` and per company in background work; Malaysia UTC+8 by default, India UTC+5:30 with Saturday school days; web `schoolToday()`). Phone numbers are
stored as +60… (`PhoneNumbers`). The mobile app has the parent area and staff school screens. `Parent` logins are managed under
School → Parents (hidden from Master → Users); class teachers are employees named on a class. Decide access with
`SchoolViewer` (admin / class teacher / parent) loaded from the database, never from ids the client sends. Live
updates: SignalR hub `/api/hubs/chat` (groups include the company; nginx `location ^~ /api/hubs/`).
Homework / diary (`HomeworkController`, `Services/HomeworkService.cs`; every country, OFF until `CompanySettings.HomeworkEnabled`, set in Company Settings → School
features or the app's School day timings): one `Homework` row per class (several classes at once = several rows, each file copied), subject = plain text. Who gives it =
`TeachingAccess`: office + all teachers named on the class any subject, timetable-only teachers their own subjects (menu `SubjectTeacher`); author or office edits.
Parents: child page → Homework / app tile, from its date on, own "Done" tick (staff never see it). `HomeworkNotices` (2-minute school-day run) sends one notice per class
at `HomeworkNoticeAt` (16:30), later additions on the next run (`NotifiedAt`). `school/me` → `homework` tells the clients. The app attaches photos only (no file picker), the web PDFs too.
Admission enquiries (India; `EnquiriesController`, `Services/Enquiries.cs`, School → Enquiries, app tile; admins + staff logins chosen in its Settings = `EnquiryStaff`, checked by
`Enquiries.LoadUserAsync`, `school/me` → `enquiries`): `Enquiry` (parent, mobile, standard wanted, `ForYear`: from November the next year) + `EnquiryFollowUp` lines (never edited); open ones always have
`NextDate`. Admit opens the New admission form filled (`?new=1&enquiry=id`); `CreateStudent` with `EnquiryId` closes it. `EnquiryNotices` = one notice per person at 9:00 on school days. Public form
`/enquiry` (`EnquiryFormController`, off until `CompanySettings.EnquiryFormEnabled`; honeypot + limits; its answers must never tell whether a mobile is known). Report, settings, admission: admins, web only.
School transport (India; School → Transport): set-up `TransportController` (`api/school/transport`, admins, branch admins their own), trips + parents + class teachers `BusController`
(`api/school/bus`), `Services/Transport.cs`. `TransportBus` / `TransportPerson` (from Staff or typed in) / `TransportRoute` + `TransportStop` (times, fee slab); `StudentTransport` = a
morning and an evening stop, either may be empty. Too many children for the seats warns but saves. A stop only SUGGESTS a slab: the fee changes when the office confirms (`FeePlans.UpdateAsync`);
`Transport.Check` lists bus and fee that don't match. Bus attendance (`TransportTrip` + `TransportTripChild`; app: Bus trips) is OFF until `CompanySettings.BusAttendanceEnabled`; a driver / attendant
login reaches only its own routes (`Transport.RoutesOf`). Parents see the attendant's number, the driver's only with `BusShowDriverPhone`. `TransportNotices`: papers / licences 30, 7, 0 days before, from 9:00.
No GPS, no SMS / WhatsApp for the bus.
Expenses & day book (India; under School Management; `Services/DayBook.cs`, `Models/DayBook.cs`, `Services/MoneyPdf.cs`): `ExpensesController` (`api/school/expenses`; admins, branch admins
their own, staff logins chosen in its Settings = `ExpenseStaff` add expenses and see only their own, `school/me` → `expenses`) and `DayBookController` (`api/school/day-book`, admins).
`MoneyEntry` = expense / other money in / cash to or from the bank: never deleted, money, date and method never edited (cancel with a reason, enter again); bus link = cost per bus.
`DayBookLine` is written only by `DayBook.SyncAsync` (2-minute run + on opening) from receipts, invoice payments, deposit refunds (`RefundMethod`; none = not in the book) and `MoneyEntry`;
pending cheques and Razorpay test payments stay out. Any new way money comes in or goes out must be added there. A closed day (`DayBookClose`, optional, in order) never changes: later corrections
become lines on the day they are noticed (`ForDate`); only the head office reopens, with a reason. Cash box per branch, starts with `DayBookStart`. Staff expense from `ExpenseNotifyFrom` (₹5,000) = notice to admins.
App: add an expense + bill photo, the month's list, today's money; closing, reports, settings, corrections web only. Not an accounting system: no ledgers, GST, Tally, budgets; salaries aren't taken from payroll.
Library (India; School → Library; `LibraryController` + `.Books` / `.Reports`, `api/school/library`, `Services/Library.cs`): OFF until `CompanySettings.LibraryEnabled` (Company Settings → School features).
Admins, branch admins their own books, librarians chosen in its Settings = `LibraryStaff` (library only, no fees; `school/me` → `library`; `libraryBooks` = switched on). `LibraryBook` (title) → `LibraryCopy` (accession no. unique per
branch, automatic or the school's own; In / Out / Lost / Damaged / Withdrawn, never deleted) → `LibraryLoan` (one open per copy). Rules in Settings (children 2 books / 7 days, staff 5 / 30, 1 renewal); over the limit or reserved = 400 with
`confirm: true`, asks first. Label QR = `LIB:{copyId}`; ID cards are read by their "Adm No:" / "Staff No:" line. USB scanners press Enter after each line: `<app-scan-box>` gathers them, never ngModel there. Late = reminder only
(`LibraryNotices`: day before, then when late), no fine. Lost / damaged with an amount waits for an admin (Lost books to bill) → ordinary `FeeInvoice`, category `Library`. TC screen lists open books; a child / employee with a book can't be deleted.
Parents: child page → Library; staff + class teachers: `school/library-books`. App: give / take back with the camera (`code_scanner.dart`, `mobile_scanner`), books, own books; adding, import, labels, lost, stock check, reports, settings web only.
School store (India; School → School Store; `StoreController` + `.Items` / `.Stock` / `.Reports`, `api/school/store`, `Services/Store.cs`): OFF until `CompanySettings.StoreEnabled` (Company Settings → School features).
Admins everything, branch admins their own branch, store staff chosen in its Settings sell and add stock only (no school fees, prices, discounts or cancelling; `school/me` → `store`; `storeBought` = parents' tile).
`StoreItem` → `StoreSize` (own stock + price). Every stock change writes a `StoreMove`; stock never goes below zero: what isn't there is sold as "to be given". `StoreSale` (`ClientKey` unique = a double click saves once) →
`StoreSaleLine` + `StorePayment`. Pay now = store receipt + day book (`DayBookLine.Store`); "Add to fees" (children only) = ordinary `FeeInvoice`, category `Store`, so it counts as unpaid fees. Stock in (`StorePurchase`) can also make the
`MoneyEntry` expense. Conflicts: the whole work is redone (`RetryAsync`). App: sell, hand over, see stock, parents' purchases; returns, discounts, two-way payment, items, sets, import, count, reports web only.
Excel import dialog shared by library and store: `school/components/sheet-import.component.ts`, `Services/ImportTable.cs`.
Visitors & Gate (India; School → Visitors & Gate; `GateController` + `.Passes` / `.Office`, `api/school/gate`, `Services/Gate.cs`, `GatePdf.cs`): OFF until `CompanySettings.GateEnabled` (Company Settings → School features).
Admins everything, branch admins their own branch, gate staff chosen in its Settings = `GateStaff` visitors and exits only (`school/me` → `gate`; `gateOn` = switched on: every staff login has My Visitors, class teachers make passes there).
`GateVisit` (Expected → Waiting / Wait / Approved / Refused / Blocked → Inside → Left; status is a concurrency token, `ClientKey` unique) and `GatePass` (Child / Staff; Pending → Approved → Out → Back). QR `VIS:{id}` / `OUT:{id}`; an ID card
finds today's pass. `GateApproval` asks the person visited (only when they have a login); the gate may let in without an answer (`NoAnswer`). Blocked = by mobile (`GateBlock`), written down, never let in by gate staff. A child goes only with a parent,
an approved pick-up person or the person on today's note (`Gate.CollectorsAsync`); anyone else needs an admin. Leaving checks the child out and tells the parents. Staff passes never touch attendance or salary. Never ask for or store Aadhaar here.
Photos go after 90 days (the register stays); `GateNotices` = one notice at `GateCloseAt` about visitors still inside. Live event `gate`. App: all gate work, approvals, passes, parents' "Left early"; blocked people, reports, settings, printing web only.
School groups / branches (one web address, `Models/Branch.cs`, Master → Branches): `BranchId` on classes, children,
parents, staff, logins, fee heads, notices, banners, stories. `BranchScopeMiddleware` sets `HrmsDbContext.BranchFilter`
(branch admin = Admin login with `User.BranchId`, else header `X-Branch-Id` from the head office's selector); EF query
filters + `StampBranches()` on save do the limiting — new school tables keyed to a student/class need a matching
filter. Branch admins only reach `[BranchAdminAllowed]` controllers and never `[HeadOfficeOnly]` actions (deny by
default, `BranchAdminGateFilter`). Payroll / leave / HR stay company-wide (one payroll). Teachers and parents aren't limited.
Report controllers marked `[StaffFollowsBranch]` (Reports, Analytics, Dashboard) also limit staff + HR rows to the picked
branch (`StaffBranchFilter`); never put it on payroll runs, approvals or statutory returns (IndiaReturns).
Help chatbot (`/api/assistant`, `AssistantController`): no AI — keyword matching (`BotMatcher`) over admin-written
`BotFaqs` (audience All/Parent/Employee; Master → Chatbot on web, More → Chatbot on mobile); unanswered questions are
logged in `BotUnanswered`. Answer buttons use shared action keys (`BotActions`) that web and mobile map to their pages.
Optional AI answers (Claude, `Services/AssistantAi.cs` + read-only `AssistantTools` scoped to the asking user): need a
key — the company's own (Chatbot → Connect AI; tested, stored AES-GCM-encrypted via `SecretBox` with a key derived from
`Jwt:Key`, so rotating JWT_SECRET_KEY means reconnecting) or the server's `ANTHROPIC_API_KEY` env fallback
(`Assistant__Model`, `Assistant__DailyLimitPerUser` optional) — **and** the company switch `AssistantAiEnabled`. Clear general FAQ matches stay free; any AI failure
falls back to the FAQ answer. Usage per question in `BotAiUsage`. Tools must never return another user's data.
Tools are offered by role (parent / employee / class teacher / admin); `suggest_page` adds a page button (keys in
`BotActions`, mapped by both clients) and `offer_download` a file button (whitelisted API paths, fetched with the token).

## Web look and feel (hrms-ui)
Shared theme in `src/theme.scss` (after styles.scss in angular.json): each section has a colour ("area") picked from
the address (`core/theme-area.ts` → `data-area` on the layout → `--area`, `--area-tint`, `--area-icon`); the compact
page header, tabs, main buttons, forms, pop-ups, tables and cards are styled there for every page (`main.page-content …`),
so prefer the shared classes (`page-header`, `table-card`, `stat-tiles`, `grade-chip`, `modal-box`…) over page-only styles.
Downloads: never save a file directly — call `saveBlob(blob, name)` (`core/file-preview.ts`) or `SchoolService.openBlob`; it opens the
preview window (`<app-file-preview>` in the app root: PDF / picture / Excel / CSV shown) and the user saves from there.
Row actions (`.actions-cell .btn-sm`): icon-only = 30px square, buttons with words grow (theme.scss).
Dates and times: always `<app-date-input>` / `<app-time-input>` (`shared/components/date-input`, `time-input`; same "yyyy-MM-dd" /
"HH:mm" values as the native inputs, dd-mm-yyyy typing, Material calendar with month/year drop-downs) — never `type="date"`/`"time"`.
Admin menu order, India schools: Dashboard, Academic Year, School Management (Enquiries, Admission, Classes, then the rest), Transport, Certificates, Fees,
Exams, Communication, Students, Staff, then HR / Insights / Master (`SchoolMenu.cs` + sidebar template); Malaysia keeps the old order. A new India page also gets a
dashboard quick action (`quickActions`, `key` = its menu key, so it shows only when switched on).
Navy sidebar + top bar (school crest, address, search → `?q=` on the children / staff lists). Signed-out pages use
`<app-auth-shell>`. Our own design — never copy another product's layout or artwork.

## Secrets — the repo is PUBLIC
Never commit `deploy/.env`, `deploy/.env.uat`, `HrmsApi/appsettings.Development.json` or any password/API key.
Secrets live only on the server. Don't print secret values in output; mask them.

## Useful commands (on the VPS)
```bash
cd /opt/hrms/deploy && docker compose ps / logs -f app / logs -f caddy
cd /opt/hrms-uat/deploy && docker compose -f docker-compose.uat.yml --env-file .env.uat logs -f app
docker compose exec db psql -U hrms -d hrms        # prod DB shell
```

## Companies (multi-tenant) — see README "Companies"
One app, **one PostgreSQL database per company**, chosen from the host name (`HrmsApi/Platform/`):
`<code>.marshrms.com` → `hrms_<code>`, bare domain → company `demo` (original DB), `admin.<domain>` → Super Admin
portal (`/api/platform/*`, master DB `hrms_master`, `PlatformDbContext`). `HrmsDbContext` connects to the current
company's database via `ITenantContext`; background work must set the company (see `BackgroundEmailService`).
Login tokens carry a `tenant` claim and only work on the issuing company. Never query across companies.
Country and type per company (`CompanySettings.Country` "MY"/"IN", `CompanyType` "Both"/"Company"/"School",
`Services/Countries.cs`), set in the Super Admin portal; defaults MY + Both = the old behaviour. Web amounts use the
`money` pipe / `money()` from `core/country.ts` (never a hard-coded "RM"). India work is on branch `india` (no upstream —
push it explicitly; only `uat` deploys); Malaysian payroll/statutory code stays untouched, India rules go alongside it.
India admission (`AdmissionController` `[RequiresIndia]`, `Services/IndiaSchool.cs`, `AdmissionForm.cs`): admission details
(`StudentAdmissions`, sent with the child as `StudentRequest.Admission`), documents (`IMediaStore`), academic years +
`StudentEnrolments` (class/roll no per year; `Student.ClassId` stays the class now, moved by "make current"), Telangana lists.
Aadhaar is stored SecretBox-encrypted with a key from `Jwt:Key` — rotating JWT_SECRET_KEY makes saved Aadhaar numbers unreadable.
Automatic admission numbers: the server always gives the next one on create (a sent number is ignored; the form shows a
read-only preview from `GET admission/next-number`); admins can correct it later on Edit. New admission → "Upload previous TC":
`POST admission/read-tc` (`Services/TcReader.cs`, `IAssistantAi.ExtractAsync`, structured output) fills only empty boxes; needs the
chatbot's AI switch + key, logged in `BotAiUsage`; the file is then saved as the child's "Transfer certificate" document.
Import (Admission → Import from Excel) takes any school's list (.xlsx/.xls/.csv, `Services/ImportColumns.cs` + `ImportWorkbook.cs`): finds the heading
row, matches columns by heading then by data, the office corrects them (`choices` JSON, sent again with the import). Only a missing name/class or a
duplicate stops a row; other unusable values are left empty with a warning (Students → "Details to fill in" = `GET admission/incomplete`).
Certificates (India; School → Certificates; `CertificatesController` `api/school/certificates`, `Services/Certificates.cs`, `CertificatesPdf.cs`; admins, branch admins their own students): the only place to give a TC, bonafide, conduct, fee paid or date of birth certificate
(not on the Edit form any more), to one student or up to 200 at once (`tc`: all or none, numbers follow on from `FirstNo`, "Fees paid" from the invoices; shortcuts from the Students list `?tab=issue&ids=` and a student's page `&student=`).
`TransferCertificate` (one valid per child, numbers go on) + `IssuedCertificate` (`Type` Bonafide / Conduct / FeePaid / BirthDate; `BON/` `CON/` `FEE/` `DOB/2026-27/001`, again from 1 every academic year); both series count all branches. What was printed is kept in `Details`
(`CertificateDetails` JSON, no Aadhaar; null on old TCs = printed from the child), so corrections on the child never change a given certificate. Never deleted: cancel with a reason, the number stays used. The list goes by academic year
(TC = by issue date); register PDF / Excel. Fee paid (`Certificates.FeesPaidAsync`): `FY2026` = by day paid (income tax), `AY3` = fees of that academic year; no deposit, library, store, unused advance or
Razorpay test money; always dated today. Own certificates and number styles
(Types and numbers, head office only; `CertificateKind`, `Services/CertificateWording.cs`): wording with `[Student]`, `[Class]`… filled in by themselves, any other `[Event]` = a box asked when issuing (at most 5, for all or per student); type `Own1`…; the wording
and values are kept in `Details.Own`. `NumberPattern` with [YEAR] / [YY] + [NO], unique per kind; `StartNo` = numbers given on paper before; built-in kinds get a row only once changed. Used kinds are switched off, not deleted. Nothing is given without "Check and edit" (`certificate-review.component.ts`, `CertificatesController.Review.cs`):
the same POSTs with `mode` draft / preview (DRAFT page, no number used), then without mode = final. The final text is kept in `Details.Print` (`CertificateText`, *stars* = bold, `Services/CertificateTexts.cs`), TC lines in `Details.TcLines` (`CertificatesPdf.TcLines`, always one page).
Fee amounts can only be left out (`Details.RemovedFees`, per term), never typed. Afterwards locked: "Correct" (`correctsId`) gives a new number with the same text and cancels the old one in one save. Web only.
Same mobile + a different parent name = separate parent without the mobile (kept in the child's notes).
Section changes (India): several students at once from the Students list (`POST admission/change-section`), only within the same standard and branch;
the next class comes only with Promotion. `UpdateStudent` refuses another standard unless `ClassChangeReason` is sent ("Correct class" on Edit, logged).
Sidebar → Students (`school/student-list`, `school/student/:id`): list + one student's page; Edit opens the usual child form
(`registrations/children?edit=<id>&from=profile`, closing returns to the page).
India exams (`ExamsController`, `Services/ExamResults.cs`, `ExamsPdf.cs`): subjects per class, exams per academic year, marks
(admin + class teachers of the class), editable grade scale (`GradeBands`, Telangana A1–E seeded), progress cards, hall tickets.
Attendance on the marks sheet (web grid; mobile: "Attendance" chip in Enter marks) (`ExamAttendances`: present / working days per exam × child, year start to that exam) prints on progress
cards; empty = counted from the daily register (`ExamResults.CardAttendanceAsync`).
Date sheet: `ExamSchedules` (exam × class × subject → date, optional times; saved for several classes at once, no
overlaps on a day, inside the exam's days; rows go when a class leaves the exam / stops taking the subject). Exams also
have centre, reporting time and rules (one per line). Hall tickets (class or one child) and the date-sheet PDF use them;
principal's signature + school seal (`CompanySettings.PrincipalSignatureData` / `SchoolSealData`) print on both and on progress cards.
Results for parents (`ExamsController.Publishing.cs`): nothing is visible until the office publishes exam × class (`ExamPublications`; admins only, on Marks & Results →
Results, web + mobile); while published that class's marks / attendance / remarks are closed (unpublish to correct). Parents: child page → Results / app tile
(`my-results`, `my-card`; current year, own child only). `CompanySettings.ResultsFeeRule` (null / DueNow / Year, all non-void invoices, next year's never count) holds back marks
AND the PDF, with `ExamFeeWaivers` per child; `ResultsShowRank` off by default. New ways to change marks must check `IsPublishedAsync`.
Exam structure (`ExamsController.Structure.cs`): co-curricular areas (`ExamAreas`, letters in `CompanySettings.ExamAreaScale`, a grade per exam × child
× area in `ExamAreaGrades`, never in totals; closed when locked / published) print on the cards; `Exam.WeightPercent` = share of the yearly result (all exams
100 together, or all null = marks added up; `ExamResults.YearlyShares` re-shares for a class that doesn't sit every exam); "Copy last year's exams"
(no days / marks). Subject teachers (timetable only) enter marks of their OWN subjects: marks endpoints use `CheckEntryAsync` + `TeachingAccess.Enters`
(timetable name = subject name / code, usual short forms in `SubjectNames`), everything else `CheckAccessAsync`; `school/me` → `marks`.
Hall tickets are issued from Exams & Subjects → Hall tickets (`HallTicketIssues`: one per exam × child with a 6-letter code; issued
children leave the list, reprints keep the code; filter by whole-year fees = all non-void `FeeInvoice`s). Marks & Results → Empty marks
list (`blank-marks`, PDF/Excel). Timetable: admins switch By class / By teacher; "Teacher's classes" (`timetable/assign`) adds one
teacher's periods in several classes at once (teacher clashes refused). Promotion: "Promote whole school" (`promotion/all`) moves every
undecided child to `SuggestNextClass` (standard + section, read from the name when not saved).
India term-wise fees (`FeeStructuresController`, `Services/FeePlans.cs`, Fees Master → Fee Structure): a structure per academic
year (tuition per class, transport slabs, one-time fees, caution deposit, terms by %); each child's `StudentFeePlan` (made in the
New admission wizard; Fee Collection only gives the one-time concession) becomes ordinary `FeeInvoice`s per term (`Category`, `TermNo`, `Title`), so
collection/receipts/parent app are shared. Discount ("fee concession") is on tuition only and given ONCE per plan (`DiscountByName/At`,
then locked; counter: `plans/{id}/concession`); admission fees are one invoice each (`Admission` / `Deposit`); receipts print "Paid for".
Re-spreading never drops a term below what was paid. Pending-fee call list: `FeeCallList` (Excel: chosen fees/terms, due by a date or whole year, both parents' phones,
siblings together). India deposit invoices (`Deposit`) show "Not paid yet" on Deposits until paid; MY deposits unchanged.
India online fee payments (Razorpay; `OnlinePaymentsController`, `Services/OnlineFeePayments.cs`, `Services/Razorpay.cs`; set-up: Master → Online
Payments, results: Fees → Online payments — one component, route data `settings`): each school connects its OWN Razorpay keys (stored SecretBox-encrypted; its bank account is set in Razorpay, not here; test keys
`rzp_test_` = no real money). The server works out / checks the amount (parts allowed from `OnlinePaymentMinAmount`), creates the order,
and records a payment ONCE (checkout signature, webhook `POST /api/payments/razorpay/webhook` with the webhook secret, or the 2-minute
background check in `SchoolDayService`) via `FeeCollectionService` — ordinary `FeeReceipt` (family receipt for siblings), method UPI/Card/Online,
reference = `pay_…`; money with no month left becomes advance. `Problem` = paid but not recorded (office checks). Refund cancels the receipt.
Class order (`Services/ClassOrder.cs`): automatic (India: standard then section; a new Nursery-C lands beside Nursery) until an admin moves a class
("Order" box in Add/Edit class, `PUT classes/order`, `CompanySettings.ClassOrderManual`); "Automatic order" goes back.
Fee structure: one tuition amount per standard covers all its sections, no per-section fees in the form (old differing ones are flagged on Edit; `FeePlans.TuitionAsync` gives a
later section its class's fee). Children without fees: "Set fees" on Edit child and at the counter (`set-fees-dialog`, shared `fee-plan-form`).
Combined invoice (`Services/CombinedInvoices.cs`): when one receipt pays a child's whole year, the separate `FeeInvoice`s are SHOWN as one (list,
detail, PDF, export, parents) — nothing is merged in the database, so cancelling the receipt brings them back. Cheque numbers in India = 6 digits.
India cheques (`FeeCheque`, `Services/FeeCheques.cs`, `FeeChequesController` `api/school/fee-cheques`, Fees → Cheques; mobile Fee collection →
Cheques to clear): a cheque at the counter or on an invoice is saved as Pending with an acknowledgement slip only — no receipt, fees stay due. "Cleared" makes the
ordinary receipt via `FeeCollectionService` (not before the cheque's date, not over 3 months old); "Bounced" needs a reason; "Removed" = entered by
mistake. Cancelling a cleared cheque's receipt puts the cheque back to Pending. `Status` is a concurrency token + unique (StudentId, ChequeNo) while
Pending, so double clicks save once. A parent's "I've paid" claim makes a receipt directly: confirm a cheque there only after it clears. MY cheques unchanged.
Counter status (`Services/CounterStatus.cs`, `status` on `fee-collection/students/{id}`, India): Due / Paid / NotDueYet / ChequeWaiting / NoFees. Web and mobile
show the payment boxes by themselves only for Due; otherwise a box ("All fees collected for 2026-27") with "Take advance payment" / "Collect early" to open them.
Staff in India: identification types Aadhaar (first; `Employee.AadhaarEncrypted`, masked, `GET employees/{id}/aadhaar` is audited) / PAN / passport;
staff ID cards, one or many (`POST employees/id-cards`, `StaffIdCardsPdf`). ID format rules on the web: `shared/india-ids.ts`; number-only boxes: `appDigitsOnly`.
India WhatsApp to parents (`WhatsAppController`, `Services/WhatsAppNotices.cs`, `WhatsAppCloud.cs`; set-up: Master → WhatsApp & SMS, message log: Fees → WhatsApp & SMS): each school connects its OWN
WhatsApp Business number (Meta Cloud API: Phone number ID + permanent token, SecretBox-encrypted) and types the names of its approved templates
(payment received / fees pending / not confirmed / admission confirmed; values always in `SuggestedText` order). On top of the app's own notices, never instead:
Fee Collection Collect (+ family), online payments (not test ones), invoice payments / claim confirm or reject, invoice send / remind, and
"WhatsApp reminders" on Fee Collection's student list (12 h gap per parent + child), and "admission confirmed" when a new child is saved
(`SchoolController.CreateStudent`, `StudentRequest.NotifyParents`, null = yes; the wizard falls back to wa.me links via `GET whatsapp/admission/{id}`). Queued in `WhatsAppMessages`, sent by `WhatsAppSender`
(kick) + the 2-minute school-day run, 3 tries; receipt PDF (`WhatsAppAttachReceipt`) / pending invoices as one PDF (`WhatsAppAttachInvoice`, `FeeInvoiceIds`) attached when the template has a document header. "Send" / "Remind" pressed in the office (`byOffice`, `WhatsAppMessage.ByOffice`)
always sends straight from the connected number, even with "Send automatically" off (that switch is only for messages nobody presses Send for); connected without
that template = a hint, never WhatsApp Web. Only a school that is NOT connected gets the parent's chat with the text typed (`whatsAppChatUrl`); nothing is queued.
Delivery status: Meta's webhook `GET/POST /api/whatsapp/webhook` (`WhatsAppWebhookController`; signed with the school's Meta App secret, SecretBox; verify token
derived from `Jwt:Key` + company, so rotating JWT_SECRET_KEY changes it) sets `DeliveredAt` / `ReadAt`, or Failed with the reason (then the SMS fallback); `Status` stays "Sent".
India SMS to parents (MSG91; `SmsController` `api/school/sms`, `Services/SmsNotices.cs`, `Msg91.cs`, same two pages): each
school's OWN MSG91 auth key (SecretBox) + MSG91 template IDs linked to DLT templates; mode `SmsMode` Off / Fallback (only when WhatsApp
can't deliver: not connected, no WhatsApp template for that kind, failed for good, or skipped because switched off — one SMS per WhatsApp
message via `SmsMessage.WhatsAppMessageId`) / Both. Queued in `SmsMessages`, sent by `WhatsAppSender` after WhatsApp + the 2-minute run.
SMS values = WhatsApp values minus parent and school (DLT text has "Dear Parent" + school name), ≤30 chars, ₹ → Rs.; Indian mobiles only.
The MSG91 v5 flow call (`/api/v5/flow`, var1… keys) wasn't verifiable from their docs — confirm with "Send a test SMS". The log merges both channels.
India payroll (`Services/IndiaPayroll.cs`, `IndiaStatutoryRateSets`, Master → Statutory Rates shows the India page): PF / ESI /
Professional Tax / TDS are stored in the SAME Payroll slots as EPF / SOCSO / EIS / PCB (`Payroll.StatutoryCountry` "IN"),
so net pay, adjustments and totals are shared; labels come from `statLabels()` (web) and the payslip PDF. Mon–Sat week.

## Database changes = EF Core migrations (PostgreSQL)
The API applies pending migrations on startup (`Program.cs`, `Data/DatabaseMigrator.cs`), so every database —
prod, UAT and each client — updates itself on deploy. A failed migration stops the app; `deploy/wait-healthy.sh`
then marks the deploy FAILED (prod has a backup from just before). Never edit an applied migration; add a new one.
Databases created before migrations existed are "baselined" automatically (InitialCreate recorded as applied).
Migrations are PostgreSQL-only; local SQL Server dev still uses EnsureCreated (`DB_AUTO_CREATE=true`).

After changing a model / `HrmsDbContext`, from `HrmsApi/` (bash):
```bash
dotnet tool restore
UsePostgreSQL=true ConnectionStrings__DefaultConnection="Host=localhost;Database=design;Username=x;Password=x" \
ASPNETCORE_ENVIRONMENT=Production JWT_SECRET_KEY=design-time-only-key-not-used-anywhere-1234567890 \
dotnet ef migrations add <DescriptiveName> --context HrmsDbContext
```
Company tables → `--context HrmsDbContext` (Migrations/). Master DB (companies, Super Admins) →
`--context PlatformDbContext -o Migrations/Platform`. Both are applied on startup (master first, then every company).
Review the generated file (watch for drops/renames that lose data), commit it with the model change, push to `uat`.
