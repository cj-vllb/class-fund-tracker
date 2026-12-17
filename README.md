<p align="center">
  <img src="wwwroot/images/social/fund-o-social-banner.png" alt="Fund-o: Class Fund Management System" width="820" />
</p>

<h1 align="center">Fund-o</h1>

<p align="center">
  <strong>Class Fund Management System</strong><br />
  Manage class funds, contributions, and financial records in one place.
</p>

<p align="center">
  <a href="https://fund-o-bthdhhduewajcrcc.japaneast-01.azurewebsites.net/"><strong>Open the live app</strong></a>
  ·
  <a href="#key-features">Features</a>
  ·
  <a href="#installation-and-local-setup">Local setup</a>
  ·
  <a href="#developers">Developers</a>
</p>

---

## About Fund-o

Fund-o is a web application for collecting and tracking money in classes and school organizations.

Class funds are often managed with group chats, paper lists and spreadsheets. It becomes hard to tell who has paid,
how much is left to collect, and where the money went. Fund-o gives each class one shared place for this:

- **Officers** (group Owner and Admins) set up what needs to be collected, review payments, and record income and expenses.
- **Members** see what they owe, submit their payments with proof, and follow the class's finances.
- **Every peso is traced.** Approved payments and manual entries become ledger records, every money-changing action is
  logged, and ledger entries are never edited or deleted (corrections are made with an opposite entry).

Fund-o is intended for students, class officers and school organizations that collect contributions, such as
class dues, event funds or project fees.

## Key Features

**Groups and membership**
- Create a group (class or organization); the creator becomes its Owner.
- Join with an 8-character join code, shown only to the Owner and Admins.
- Archive and unarchive groups per user, leave a group, and move a group to Trash (restorable for 30 days; only the
  Owner can delete permanently).
- Member directory with public profile popups; remove members and manage Admins under fixed role rules.

**Role-based group permissions**
- Per-group roles: **Owner**, **Admin** and **Member**. Permissions are always checked against the database role.
- Owners and Admins can switch to a **Member View** to see the dashboard as a member does (display only).

**Subclasses (collections)**
- Create and edit Subclasses: the individual things a class collects money for, with a target or per-member amount,
  start and end dates, and an optional subset of involved members.
- Close, archive (keeping its financial history) and restore Subclasses, or delete one permanently after an explicit
  confirmation.

**Contributions and payments**
- Members submit their own payments with an optional proof image; officers approve or reject them.
- Officers can record a payment directly or mark a member's remaining balance as paid.
- Over-payments beyond a member's expected amount are refused.

**Financial tracking**
- A group ledger of Income and Expense entries; approving a payment adds its income entry automatically.
- Summary page with period totals and **CSV export**, plus a class Details page.
- Activity history per group and a personal history across all your groups.

**Notifications**
- In-app notifications for payments, approvals, membership changes and more.
- **Notification preferences** per group: each person chooses which categories they receive.

**Accounts and profiles**
- Registration and login with strong password rules and account lockout after repeated failed attempts.
- Password reset by email.
- Profile with name, section, nickname, short description, position and profile picture.

## Screenshots

### Landing Page

![Fund-o landing page](docs/screenshots/landing-page.png)

## Technology Stack

| Area | Technology |
|---|---|
| Language | C# |
| Framework | ASP.NET Core MVC on **.NET 11** (`net11.0`) |
| Data access | Entity Framework Core **11.0.1** (SQL Server provider) |
| Database | Microsoft SQL Server (Azure SQL in production) |
| Authentication | ASP.NET Core Identity (cookie authentication) |
| Email | MailKit 5.1.0 over SMTP (password reset emails) |
| Front end | Razor views, HTML, CSS, JavaScript, Bootstrap, jQuery |
| Hosting | Microsoft Azure App Service, deployed with GitHub Actions |
| Version control | Git and GitHub |

## System Architecture

Fund-o is a single ASP.NET Core MVC application:

- **Models** (`Models/`): the data the app stores, such as `Group`, `GroupMember`, `Fund` (shown as "Subclass" in the
  UI), `Obligation`, `Contribution`, `FinancialTransaction`, `ActivityLog` and `Notification`.
- **Views** (`Views/`): Razor pages that render the user interface, with shared layouts for the group list, the group
  workspace and public pages.
- **Controllers** (`Controllers/`): handle requests, check the user's group membership and role, and return pages or
  JSON. The large dashboard controller is split into partial classes by area.
- **Services** (`Services/`): shared logic such as notifications, membership rules, email, profile images and the
  scheduled Trash cleanup.
- **`ApplicationDbContext`** (`Data/`): the Entity Framework Core context. It maps the models to SQL Server tables,
  defines keys, unique indexes and relationships, and extends the ASP.NET Core Identity tables.

Controllers read and write data through `ApplicationDbContext` with EF Core; there is no separate repository layer.
Money-changing operations run inside database transactions so that the payment, its ledger entry, the activity log and
the notifications are saved together or not at all. Schema changes are managed with EF Core migrations
(`Migrations/`).

## Installation and Local Setup

### Prerequisites

- [.NET 11 SDK](https://dotnet.microsoft.com/download)
- SQL Server for local development (SQL Server Express, Developer edition or LocalDB)
- Git
- Optional: Visual Studio or Visual Studio Code

### 1. Clone the repository

```bash
git clone https://github.com/cj-vllb/class-fund-tracker.git
cd class-fund-tracker
```

### 2. Configure your local database connection

Use your **own local** database. Keep your connection string out of Git by storing it in
[user secrets](https://learn.microsoft.com/aspnet/core/security/app-secrets) (the project already has a
`UserSecretsId`):

```bash
dotnet user-secrets set "ConnectionStrings:DefaultConnection" "Server=(localdb)\MSSQLLocalDB;Database=FundoDev;Trusted_Connection=True;TrustServerCertificate=True"
```

Adjust the server name for your machine. Never commit connection strings, and never point a local setup at the
production database.

### 3. Configure email (optional for development)

In Development, email settings are optional. Without them, the app sends nothing and only logs that an email would
have been sent. To test real password reset emails, set your own SMTP account in user secrets:

```bash
dotnet user-secrets set "Smtp:SenderEmail" "<your sender address>"
dotnet user-secrets set "Smtp:Username" "<your SMTP username>"
dotnet user-secrets set "Smtp:Password" "<your SMTP app password>"
```

Outside Development, the app requires complete `Smtp` settings and an https `App:PublicBaseUrl`, and refuses to start
without them. In Azure these are provided as App Service settings, never in committed files.

### 4. Create the local database schema

The app does not create or migrate the database on startup. Apply the migrations to **your local database**:

```bash
dotnet tool restore
dotnet ef database update
```

### 5. Run the application

```bash
dotnet run
```

Then open `http://localhost:5218`. Create an account through the normal Register page.

## Project Structure

```text
class-fund-tracker/
├── Controllers/            Account, Group, Dashboard (partial classes), Profile, Notifications, Home
├── Data/                   ApplicationDbContext (EF Core + Identity)
├── Migrations/             EF Core migrations
├── Models/                 Entity classes
├── Services/               Notifications, membership rules, email, Trash cleanup, profile images
├── ViewComponents/         Profile menu and Admin/Member view toggle
├── ViewModels/             Page models, constants and site branding
├── Views/                  Razor views and shared layouts
├── wwwroot/                CSS, JavaScript, images, favicon and third-party libraries
├── .github/workflows/      GitHub Actions build and Azure deployment
├── Program.cs              App startup and configuration
└── ClassFundTracker.csproj Project file
```

## Deployment

**Live application:** https://fund-o-bthdhhduewajcrcc.japaneast-01.azurewebsites.net/

Fund-o is hosted on Microsoft Azure App Service. The GitHub Actions workflow in `.github/workflows/main_fund-o.yml`
builds, publishes and deploys the app when changes are pushed to `main`. Database migrations are applied separately
as a deliberate step, not on startup.

## Developers

Fund-o was developed by **Group 9**. Roles are as stated on the app's About Us page.

| Name | Role | GitHub |
|---|---|---|
| Nance Drei D. Canlas | Backend developer, Scrum master | _To be added_ |
| Natasha Dela Bajan | Frontend developer, web designer | _To be added_ |
| Marc Laurence Jayan | Backend developer, Scrum master | _To be added_ |
| Christian Jan Villalba | Backend and database developer | [@cj-vllb](https://github.com/cj-vllb) |
| Marianne Criz Zaragoza | Frontend developer, analyst, technical writer | _To be added_ |

## Academic Information

| | |
|---|---|
| Institution | Polytechnic University of the Philippines |
| Section | _To be confirmed_ |
| Group | Group 9 |
| Subject | _To be confirmed_ |
| Project | Fund-o: Class Fund Management System |
| Instructor | _To be confirmed_ |

## License and Academic Use

This repository does not include a license. Fund-o is an academic group project by Group 9, and all rights remain
with its developers. Please contact the developers before reusing, modifying or redistributing any part of it.

Third-party libraries in `wwwroot/lib` (Bootstrap, jQuery, jQuery Validation) are distributed under their own licenses,
included in their folders.
