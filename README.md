# erpwithclaude

A cloud ERP for assembly manufacturers in Türkiye. This is the first prototype, with an invented bicycle factory as sample data.

## Try it

You need Docker.

```
cp .env.example .env      # then choose the two passwords
docker compose up --build
```

Open http://localhost:8080 and sign in with your `DEMO_PASSWORD` as one of `admin@`, `planning@`, `production@`, `supplychain@`, `sales@`, `warehouse@` or `finance@demo.local`.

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
- Capacity is checked by week. It gives a warning and does not move dates.

### Rules the cost follows

- Landed cost is goods + freight + insurance + duty + fees, depending on the delivery terms (EXW to DDP). Import KDV is shown and left out of the cost.
- Fees are per shipment and spread over the quantity that would really be ordered.
- Actual job cost uses hours worked and each employee's monthly cost. Finishing a job fixes its material cost at that day's prices.
- Stock and time entries cannot be changed, only corrected with a new entry. Prices, BOM lines, wages and rates have validity dates.

## Develop

Needs .NET 10, Node 22 and PostgreSQL 16 with a user `erp` / `erp` that may create databases.

```
ConnectionStrings__Erp="Host=localhost;Database=erp;Username=erp;Password=erp" Demo__Password=choose-one \
  ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://localhost:5080 dotnet run --no-launch-profile --project src/Erp.Api
cd web && npm install && npm run dev
dotnet test tests/Erp.Tests      # drops and rebuilds the database erp_test
```

## Not in the prototype yet

- e-Fatura, e-İrsaliye and accounting export
- Quotes, customer price lists and partial deliveries
- Lots and stock locations, stock counts and corrections on screen
- Sending email from the software: it opens your own email program
- Editing suppliers, routes, work centres, employees, exchange rates and holidays on screen. Religious holidays are not in the sample calendar.
- Everything needed to run it on the internet: https, backups, password reset
