# erpwithclaude

A cloud ERP for assembly manufacturers in Türkiye. This is a prototype, with an invented bicycle factory as sample data.

## Try it

You need Docker.

```
cp .env.example .env      # then choose the two passwords
docker compose up --build
```

Open http://localhost:8080 and sign in with your `DEMO_PASSWORD` as one of `admin@`, `planning@`, `production@`, `supplychain@`, `sales@`, `warehouse@`, `quality@`, `maintenance@` or `finance@demo.local`.

**The late-material test:** as admin, open Tedarik (Supply), choose "Tarihi değiştir" on PO-1001, move the date two weeks later and press "Etkisini gör". It lists the orders and jobs that move, their new dates and the lost margin. Nothing is saved until you confirm.

## How it is built

| Folder | What it holds |
|---|---|
| `src/Erp.Core` | Planning, landed cost, job cost. Pure calculation, no database. |
| `src/Erp.Api` | Server, PostgreSQL model, permissions, PDF and Word documents. |
| `web` | React screens. Texts are in `web/src/i18n`, one file per language. |
| `tests` | Engine tests with hand-checked numbers, and server tests on a real database. |

### Rules the planner follows

- Orders are served by promised date. Each need takes stock first, then open shipments, then a new job or purchase.
- Purchases are dated as late as possible. If an order is late anyway, its other parts move to the new date too.
- Every job, purchase and shipment is linked to the orders it serves.
- A job passes through its product's steps in order, such as assembly line, paint shop, packaging. Each step is a sub-job on one production line, and its good pieces are handed to the next.
- Every line has its own shifts and calendar. The planner uses the line that can finish first, unless a person chooses one.
- Parts for the whole job leave the stock when its first step is finished.

### Rules the cost follows

- Landed cost is goods + freight + insurance + duty + fees, depending on the delivery terms (EXW to DDP). Import KDV is shown and left out of the cost.
- Fees are per shipment and spread over the quantity that would really be ordered.
- Actual job cost uses hours worked and each employee's monthly cost. Finishing a job fixes its material cost at that day's prices.
- Stock and time entries cannot be changed, only corrected with a new entry. Prices, BOM lines, wages and rates have validity dates.

### Orders, invoices and despatch notes

- Cancelling an order, fully or partly, needs a reason. Parts bought for that order are proposed as charges. Sales can change the list, and Finance checks it before it becomes an invoice.
- Shipping an order takes it out of stock and writes an e-İrsaliye in one step. Orders are shipped whole.
- e-Fatura, e-Arşiv and e-İrsaliye files follow UBL-TR 1.2. Numbers have no gaps, and the number of a cancelled document is never used again.
- **Nothing is sent to the tax office yet.** To connect an integrator, write a class for `IEDocumentGateway` and choose it with the setting `EDocuments:Provider`.
- Before real use, an accountant must confirm the KDV rates (also on cancellation charges), the document series and the export details.

### Money owed

- Balances are worked out from invoices, supplier bills and payments. They are not stored, so they cannot drift.
- A payment can settle several invoices, part of one, or one in another currency. What is left stays as an advance.
- Payments are never changed or deleted, only cancelled with a reason. The invoices they settled open again.
- These are records. Nothing here moves money at a bank.

### Quality, batch and serial numbers, returns

- A stock card says whether the item gets batch numbers, serial numbers or none, and whether it is checked on arrival or after production.
- Goods waiting for a check cannot be used or shipped. The planner still counts them as stock.
- The history of a number shows its supplier shipment, the job that used it and the order it went to. Links between parts and finished products are per job, not per single bicycle.
- Returned goods wait for a check too, and are not planned as stock until they pass. Finance decides on the credit.
- Before real use, an accountant must confirm how return invoices and their KDV are recorded.

### Sales prices

- An item can have prices in several currencies, for everyone or for one customer, from a quantity and with dates. A customer's own price goes first, then the asked currency. If only another currency has a price, it is converted at the day's rate.

### Machine maintenance

- Regular maintenance is due after some days, some running hours, or whichever comes first. Its hours, and those of a breakdown, are taken from the line in the production plan. The effect on customer orders is shown before saving.
- Running hours are the planned hours of finished sub-jobs, not a meter reading.

### Customer relations

- Tickets can be linked to an order, a return and a serial or batch number. A number is only accepted for the customer who received it.
- Contacts are personal data. They can be deleted, and the log never holds their names, phones or emails.

### Accounting

- Invoices, bills and payments become suggested entries on the Turkish uniform chart of accounts. Finance reviews and enters them. If a document is cancelled or changed, the correction is suggested. The database refuses to change an entry, or to keep one that does not balance.
- What each customer and supplier owes always equals the money screen, because those accounts cannot be typed by hand.
- Closing a month works out materials used, cost of production and of sales, currency differences, KDV and advances, then locks the month. Stock is valued at the calculated cost of the last day.
- Wages, depreciation, rent and bank costs are typed by hand.
- **These are not official books.** There is no e-Defter and no year-end closing, and entry numbers are not official journal numbers. An accountant must confirm the accounts and the method before real use.

### Barcodes

- Labels are PDFs. The scan page works with a hand scanner, typing, or a phone camera. Browsers allow the camera only over https (or on localhost).

### Reports

- Sales are delivered orders before KDV. A delivery is on time when it is at the customer by the promised day; a supplier shipment is measured against the first confirmed date.
- Only roles that may see costs can open the reports, and each figure follows the same permissions as its own page.

### Log

Every sign-in and every add, change and delete is written with who, when, and the old and new values. The database refuses to change or delete log entries.

## Develop

Needs .NET 10, Node 22 and PostgreSQL 16 with a user `erp` / `erp` that may create databases.

```
ConnectionStrings__Erp="Host=localhost;Database=erp;Username=erp;Password=erp" Demo__Password=choose-one \
  ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://localhost:5080 dotnet run --no-launch-profile --project src/Erp.Api
cd web && npm install && npm run dev
dotnet test tests/Erp.Tests      # drops and rebuilds the database erp_test
```

## Not in the prototype yet

- e-Defter, year-end closing, payroll
- A customer portal: only your own people use tickets
- The live connection to an e-Fatura integrator
- Partial deliveries, stock locations
- Sending email from the software: it opens your own email program
- Religious holidays: enter them each year under Kayıtlar (Records)
- Everything needed to run it on the internet: https, backups, password reset

The second database migration cannot be undone. Back up the database before you update.
