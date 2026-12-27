# Changes

What users notice, newest first.

## Unreleased

### Changed

- Net profit takes off idle wages in production and costs that reached no job. Products, customers and orders keep their own profit

## 0.1.0 (2026-12-27)

The first numbered version. It is a prototype for trying out, not yet for real business data.

### Added

- Departments with a type (production, support, management), each a cost centre. Bills and other expenses are booked to them, and support costs are shared over production
- An hourly overhead rate for each department, suggested from real costs and used after finance approves it, in place of one percentage
- Jobs keep their planned cost, production enters the parts really used, and the job shows why the cost is different
- Net profit by product, customer and order, with an Excel file, and overhead spent against overhead charged for each month
- A schedule: drag jobs to another day or line, and see which orders become late before you save
- Cost simulation: try a new exchange rate, supplier, material price, freight or labour cost, see the effect on cost and margin, and make a quote with the new prices
- A dashboard as the first page: what needs attention for your role, the next deliveries and shipments, how busy the lines are, and sales for roles that may see costs
- Excel import for departments, suppliers, parts, bills of materials, prices and stock, with a check before saving
- A start without sample data (`sh start.sh empty`), and a guide for moving your own data in English and Turkish
- Bills of materials with sub-parts at any depth, stock cards with pictures, supplier codes, lead times and dated price lists
- Planning that orders materials as late as possible, and shows the effect of a late shipment before saving
- Production jobs with steps on several lines, shifts, a calendar and a Saturday suggestion
- Import and export costs by delivery terms, and job costs from hours worked
- Quotes, orders, shipping, cancellation charges, e-Fatura, e-Arşiv and e-İrsaliye files (not sent anywhere yet)
- Payments and what is owed, in several currencies
- Quality checks, batch and serial numbers, customer returns, barcode labels and scanning, reports
- Sales prices per customer, currency and quantity
- Machine maintenance that takes hours from the production plan
- Customer contacts, follow-ups and tickets
- Accounting entries on the Turkish chart of accounts, month closing, income statement and balance sheet
- Nine roles with permissions, and a log that cannot be changed
- Warehouses with shelves, transfers and stock counts, and orders shipped in parts with an invoice for each delivery
- Subcontracting (fason): send the pieces of a job out for one step, see what is still there, take it back in parts, and get the charge into the job cost
- BOM versions with dates, what changed, and the jobs that use each version
- Purchase requests with offers from several suppliers, a comparison by cost at our door, and approval limits by amount
- A sales forecast that buys parts with a long lead time before orders arrive
- Turkish and English screens
- `start.sh`, installation guides in English and Turkish, and automatic tests on GitHub
- A page with pictures of every main screen

### Fixed

- An order no longer takes the products of a job that was made for another order, and a job that starts later no longer takes parts an order needs first
- The amount to bill for a purchase was wrong when the supplier sells in another unit than the stock unit
- Percentages in English are written 34%, not %34
