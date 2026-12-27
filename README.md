# erpwithclaude

An ERP for assembly manufacturers in Türkiye: orders, planning, production, supply, costs, customers and accounting in one place. The screens are in Turkish and English.

**This is a prototype.** It runs on your own computer with an invented bicycle factory as sample data. It is not ready for real business data or for the internet.

[Screenshots](docs/screenshots.md) · [Installation](docs/install.md) · [Kurulum (Türkçe)](docs/kurulum.md) · [Moving your data](docs/migrate.md) · [Veri taşıma (Türkçe)](docs/veri-tasima.md) · [Rules](docs/rules.md) · [Changes](CHANGELOG.md) · [Contributing](CONTRIBUTING.md)

![A late shipment: the orders and jobs that move, and the lost margin](docs/images/late-material.png)

## What it does

| Area | What you can do |
|---|---|
| Dashboard | What needs attention for your role, next deliveries and shipments, busy and free lines |
| Sales | Quotes that become orders, prices per customer, currency and quantity, cancellation charges |
| Cost simulation | What a new exchange rate, supplier, material price, freight or labour cost does to cost and margin, before you quote |
| Planning | Products made of sub-parts at any depth. Materials are ordered as late as possible, and a late shipment shows which orders it moves |
| Production | Jobs that pass from line to paint shop to packaging, shifts per line, a schedule where you drag jobs and see which orders become late, a calendar of busy and free weeks, work sent to subcontractors, BOM versions, machine maintenance |
| Supply | Several suppliers per part with dated price lists, lead times, sea and air freight, customs duty and fees, purchase orders as PDF or Word, offers from several suppliers with approval limits, a sales forecast for parts that take long |
| Stock | Warehouses and shelves, transfers, stock counts, orders shipped in parts |
| Quality | Checks, batch and serial numbers, customer returns, barcode labels and scanning |
| Customers | Contacts, notes, follow-ups and tickets |
| Costs | Costs by department, hourly overhead rates, planned against actual job cost with the reasons, net profit by product, customer and order |
| Money | Invoices, payments, what is owed, suggested entries on the Turkish chart of accounts |
| Your own data | Departments, suppliers, parts, bills of materials, prices and stock from one Excel file, checked before it is saved |
| Control | Nine roles with their own permissions, and a log of every sign-in and change |

| Production calendar | Bill of materials | Accounting |
|---|---|---|
| [![Production calendar](docs/images/production-calendar.png)](docs/screenshots.md#production) | [![Bill of materials](docs/images/stock-card.png)](docs/screenshots.md#supply-and-stock) | [![Accounting](docs/images/accounting.png)](docs/screenshots.md#money) |

[See all screens](docs/screenshots.md)

## New in 0.1.0

**Your own data**
- Load departments, suppliers, parts, bills of materials, prices and stock from [one Excel file](docs/screenshots.md#excel-import), with a template to download
- Start without the sample data, and follow the guide in [English](docs/migrate.md) or [Turkish](docs/veri-tasima.md)

**Stock and purchasing**
- [Several warehouses with shelves](docs/screenshots.md#stock-places), transfers and stock counts
- Orders shipped in parts, with an invoice for each delivery
- [Purchase requests](docs/screenshots.md#purchase-requests) with offers from several suppliers and approval limits by amount
- A [sales forecast](docs/screenshots.md#sales-forecast) that buys parts with a long lead time before orders arrive

**Production**
- A [schedule](docs/screenshots.md#schedule): drag jobs to another day or line and see which orders become late
- [Subcontracting (fason)](docs/screenshots.md#subcontracting): what is still out, what came back, and its cost in the job
- [BOM versions](docs/screenshots.md#bom-versions) with dates and what changed

**Costs**
- [Cost simulation](docs/screenshots.md#cost-simulation) for a new exchange rate, price or supplier
- [Departments as cost centres](docs/screenshots.md#costs) (production, support, management), each with an hourly overhead rate
- Planned against actual job cost, with the reasons for the difference
- Net profit by product, customer and order

**First page**
- A [dashboard](docs/screenshots.md#dashboard) that fits your role

| Schedule | Cost simulation | Net profit |
|---|---|---|
| [![Schedule](docs/images/schedule.png)](docs/screenshots.md#schedule) | [![Cost simulation](docs/images/cost-simulation.png)](docs/screenshots.md#cost-simulation) | [![Net profit](docs/images/costs-profit.png)](docs/screenshots.md#costs) |

The full list is in [Changes](CHANGELOG.md).

## Start it

1. Install [Docker Desktop](https://docs.docker.com/get-started/get-docker/) and **open it once**.
2. Download this repository (**Code > Download ZIP**) and unpack it.
3. Open Terminal in that folder and run:

   ```
   sh start.sh
   ```

4. Open http://localhost:8080 and sign in as `admin@demo.local` with the password `erp-test-2026`.

On Windows, or if a step fails, follow the [installation guide](docs/install.md). It also covers stopping, updating and starting again with fresh data.

## First things to try

1. In **Supply**, press **Change date** on PO-1001, choose a day two weeks later and press **See the effect**. Nothing is saved until you confirm.
2. In **Production calendar**, see which lines are busy and whether Saturday work would help.
3. Sign in as another role to see how the permissions differ: `sales@`, `planning@`, `production@`, `supplychain@`, `warehouse@`, `quality@`, `maintenance@` or `finance@demo.local`, all with the same password.

To try it with your own factory, start it without the sample data and load an Excel file: see [Moving your data](docs/migrate.md).

## Before real use

- **An accountant must check it:** KDV rates, document series, export details, return invoices, the accounts and the closing method. The books here are not official books.
- **Nothing is sent to the tax office.** e-Fatura and e-İrsaliye files are prepared, but no integrator is connected.
- **It has no protection for the internet yet:** no https, backups or password reset.

Also missing: e-Defter, year-end closing, payroll, a customer portal, official e-İrsaliye for transfers and subcontracting, and sending email from the software (it opens your own email program). Religious holidays are entered by hand each year under Records.

## How it is built

.NET 10, PostgreSQL 16 and React with TypeScript, in Docker.

| Folder | What it holds |
|---|---|
| `src/Erp.Core` | Planning, landed cost, job cost, bookkeeping. Pure calculation, no database. |
| `src/Erp.Api` | Server, database model, permissions, PDF and Word documents |
| `web` | Screens. Texts are in `web/src/i18n`, one file per language. |
| `tests` | Calculations with hand-checked numbers, and server tests on a real database |

To work on the code, see [CONTRIBUTING.md](CONTRIBUTING.md).

## License

No license has been chosen yet, so all rights are reserved.
