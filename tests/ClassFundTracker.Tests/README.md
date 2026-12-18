# ClassFundTracker.Tests

NUnit tests for Fund-o. Tests are run by the developer through **Visual Studio Test Explorer**
(open `ClassFundTracker.slnx`, then Test > Run All Tests). The command-line equivalent is
`dotnet test ClassFundTracker.slnx` from the repository root.

## Strategy

The suite has **exactly 20 documented test cases across five stages** (TC01-TC20). Every NUnit test method
corresponds to one officially documented test scenario; there are no extra, undocumented or parameterized
tests (no `[TestCase]`), so Test Explorer discovers exactly one case per scenario.

A scenario's checks live inside its one test method: a list of inputs with expected results, checked in a
loop inside `Assert.Multiple`, or a step-by-step workflow. Every assertion message names the input or step it
checks, so a failure still points at the exact rule that broke. In a workflow, an exception in an early step
stops the later steps of that test.

Priorities: financial correctness, authorization, data integrity, feature workflows and important failure
scenarios. Test infrastructure stays minimal.

## Stages

| Stage | Folder | Test cases | Status |
|---|---|---|---|
| 1 Unit testing | `Unit/` | TC01-TC05 | Implemented |
| 2 Money workflow and authorization | `Data/` | TC06-TC11 | Implemented |
| 3 Groups, membership, Subclasses, Trash, notification settings | `Data/` | TC12-TC16 | Planned |
| 4 and 5 | `Concurrency/`, `Web/` | TC17-TC20 | Scenarios to be documented |

### Stage 1: unit testing (no database)

| Test case | File | Scenario |
|---|---|---|
| TC01_DashboardCurrencyFormatting | `Unit/DashboardFormatTests.cs` | Peso format: sign, separators, two-decimal rounding, negative, zero, dash for no amount; invariant under a German server culture |
| TC02_MoneyInputValidation | `Unit/MoneyInputTests.cs` | Accepted amount formats; comma only as a thousands separator; signs, exponents, text, currency sign, non-ASCII digits and over-long input rejected; range left to the caller |
| TC03_GroupMembershipAuthorization | `Unit/GroupMembershipRulesTests.cs` | Who may remove whom (full role matrix), nobody removes themselves, unknown or differently cased roles grant nothing |
| TC04_SubclassFrequencyValidation | `Unit/SubclassFrequencyTests.cs` | Accepted frequency values, default OneTime, trimming, rejected case/label variants, stored-value fallback and UI labels |
| TC05_EmailVerificationThrottling | `Unit/VerificationEmailThrottleTests.cs` | 60 s cooldown, 5 per address per 24 h, 10 per IP per hour, separate buckets, shared unknown-IP bucket |

### Stage 2: money workflow and authorization (SQLite in-memory)

Controllers are created directly with a real `ApplicationDbContext` on a private SQLite in-memory database,
a signed-in `ClaimsPrincipal`, a real `UserManager` and the real `NotificationService`.

| Test case | File | Scenario |
|---|---|---|
| TC06_ContributionSubmission | `Data/ContributionSubmissionTests.cs` | A submitted payment waits for approval with no ledger entry; approved + waiting never exceed the amount owed (exact remainder accepted, obligation reused); closed, archived and not-selected Subclasses refuse payments |
| TC07_ContributionApprovalAndRejection | `Data/ContributionReviewTests.cs` | Approval creates exactly one linked Income entry, log and notifications; no double approval; over-payment and archived Subclass refused; rejection creates no money and frees the balance; an approved payment can't be rejected |
| TC08_AdminPaymentRecording | `Data/AdminPaymentTests.cs` | An admin's recorded payment is saved Approved with its Income entry, log and notification; refused when a waiting submission already covers the balance |
| TC09_MarkPaidAndBalanceCalculation | `Data/MarkPaidTests.cs` | Mark Paid records exactly the remaining balance; nothing is recorded with an outdated balance or when already paid in full |
| TC10_LedgerAndFinancialSummary | `Data/LedgerAndBalanceTests.cs` | Income/expense entries and the group balance; payer/Subclass from another group refused; the Summary counts only approved money minus expenses |
| TC11_GroupAccessAndAuthorization | `Data/GroupAccessTests.cs` | Members get 403 on admin actions (also with the Admin view cookie); other groups' IDs and admins get 404; non-members, removed members and trashed groups get 404 on every money action and the summary; nothing is written |

### Stage 3 plan: five test cases (not implemented yet)

Stage 3 also takes over the coverage of the former unit tests `NotificationSettingsTests.cs` (15 cases) and
`TrashPolicyTests.cs` (16 cases), removed during the 20-test consolidation. Their expected values are kept here
so nothing is lost:

| Test case | Scenario |
|---|---|
| TC12_GroupCreationAndJoining | Creating a group makes the creator its active Owner with a unique 8-character join code (no 0/O/1/I/L); joining by code adds a Member; a former member who rejoins is reactivated, never duplicated; joining a trashed group or with a wrong code fails. |
| TC13_MembershipManagement | Leave, Remove Member and Manage Admins applied through the real actions: the Owner can't leave or be removed; an Admin can be removed/demoted only by the Owner; no action leaves the group without an active Owner/Admin (`HasOtherManagerAsync`); removed members become inactive and keep their history. |
| TC14_SubclassManagement | Create/edit a Subclass (admins only); "Select Members" (`FundMember`; only active members of the group, a member with payments stays selected); archive is refused while a payment waits for approval, otherwise keeps every payment and ledger entry; restore makes it Active again; permanent delete requires an explicit confirmation (`confirmPermanent`) and then removes the Subclass with all of its own records (ledger entries, payments, obligations, member selection), never another Subclass's. |
| TC15_TrashLifecycleAndRetention | See the retention checks below, plus: moving to Trash and restoring are Owner-only; `TrashCleanupService.PurgeExpiredAsync` removes an expired empty group but **never** a group with semesters, funds, obligations or transactions; the Owner's permanent delete (`GroupPurge`) removes every record of that group and nothing of other groups. |
| TC16_NotificationPreferences | See the preference checks below, plus: after a member turns a type off (`SaveNotificationSettings`), `NotificationService` no longer delivers that type to them in that group; Restore Defaults turns it back on. |

**TC15 retention checks (from `TrashPolicyTests.cs`)**, with deletion time 2026-01-01 08:30 UTC:

- `RetentionDays` is 30; `PurgeAfter` = 2026-01-31 08:30 UTC.
- `IsExpired`: false one second before 30 days, true at exactly 30 days; without `now` it uses the current UTC time
  (deleted 1 day ago: false, 31 days ago: true).
- `DaysRemaining` rounds up and never goes below zero: after 0 days 30, 0.5 days 30, 1 day 29, 29.04 days 1,
  30 days 0, 45 days 0.
- `DaysSinceDeleted` counts whole days and never goes below zero: 0 -> 0, 0.99 -> 0, 1 -> 1, 31.5 -> 31,
  -2 (clock behind the deletion time) -> 0.

**TC16 preference checks (from `NotificationSettingsTests.cs`)**, using the real role stored in the database:

- `NotificationSettings.For("Owner")` = ContributionSubmitted, ContributionApproved, ContributionRejected,
  PaymentRecorded, SubclassCreated, SubclassUpdated, MemberJoined, MemberLeft, MemberRemoved (no AdminRole).
- `For("Admin")` = ContributionSubmitted, ContributionApproved, ContributionRejected, PaymentRecorded,
  SubclassCreated, SubclassUpdated, MemberJoined, MemberLeft, AdminRole (no MemberRemoved).
- `For("Member")` = ContributionApproved, ContributionRejected, PaymentRecorded, SubclassCreated,
  SubclassUpdated, AdminRole.
- An unknown or differently cased role ("", "owner", "Moderator") gets exactly the Member categories.
- `For` keeps the order of `NotificationSettings.Categories`.
- Category keys are unique, and each notification type belongs to exactly one category.
- `ConfigurableTypes` contains every `NotificationTypes` constant except `AddedToGroup` (sent at join time,
  before anyone could choose).
- The AdminRole category covers exactly PromotedToAdmin and RemovedAsAdmin.
- `DescriptionFor`: the Owner sees a category's `OwnerDescription` when it has one (ContributionApproved);
  Admins and Members see the normal `Description`; a category without an owner text (MemberJoined) shows the
  normal `Description` to the Owner too.

### Removed during consolidation, not planned elsewhere

- `DashboardViewModeTests.cs` (8 cases): exact parsing of the `cft_view_{groupId}` cookie. Its security
  property (the cookie never grants anything) stays covered by TC11.
- `DatePeriodResolutionTests.cs` (18 cases): Summary period boundaries (week from Sunday, month, last month,
  year, Philippine "today") and custom-range validation (format, end before start, 5-year maximum). TC10 still
  exercises a valid custom range through the real Summary endpoint.
- `Infrastructure/PrivateMethod.cs`: only used by `DatePeriodResolutionTests.cs`.

## Infrastructure (kept minimal)

- `Infrastructure/ManualTimeProvider.cs`: a hand-moved clock for TC05.
- `Infrastructure/TestDatabase.cs`: one private SQLite in-memory database per test, built from the real
  `ApplicationDbContext` model, plus seed methods (user, group, member, Subclass, contribution).
- `Infrastructure/TestControllers.cs`: builds a real `DashboardController` for one signed-in user.

### What Stage 2 does not cover

Controllers are called directly, so the MVC pipeline is skipped: `[Authorize]`, antiforgery validation and
model binding / `[Required]` validation are not exercised. Proof uploads and Razor view rendering are also not
exercised.

### SQLite limitations

- No real row locks or isolation: `LockFundAsync` and `IsolationLevel.Serializable` run, but a single
  connection can't show what happens under parallel requests (a later stage on SQL Server).
- Decimals are stored as text. EF Core's SQLite provider still sums and compares them correctly (`ef_sum`,
  `ef_compare`), but tests compare decimal values in memory rather than in SQL queries.
- The filtered unique index on `FinancialTransactions.ContributionId` and `Restrict` foreign keys are created
  and enforced (`Foreign Keys=True`), but SQL Server-specific behaviour (error numbers, deadlock handling in
  `IsDatabaseFailure`) is not reproduced.

### Known issue for a concurrency stage

`CLAUDE.md` §5 lists the over-payment checks in `AddContribution`, `RecordPayment` and `ApproveContribution` as
running outside a serializable transaction. The current code re-checks them inside a transaction after taking
the Subclass row lock (`LockFundAsync`), which should close that gap on SQL Server. Only real parallel requests
on SQL Server can confirm it; no intentionally failing test is part of the normal suite.

## Rules

- Tests never read `appsettings.json` or `DefaultConnection`, and never connect to the development or
  production database. Database tests create their own disposable databases.
- Each test arranges its own data; no test depends on another test or on the order they run in.
- Never weaken application validation or security to make a test pass. If a test shows a real problem,
  report it.
