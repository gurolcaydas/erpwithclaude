# How the ERP decides

The rules behind the plan, the costs, the documents and the books. Read this before you change a calculation, or to check a number.

## Rules the planner follows

- Orders are served by promised date. Each need takes stock first, then open shipments, then a new job or purchase.
- Purchases are dated as late as possible. If an order is late anyway, its other parts move to the new date too.
- Every job, purchase and shipment is linked to the orders it serves.
- A job passes through its product's steps in order, such as assembly line, paint shop, packaging. Each step is a sub-job on one production line, and its good pieces are handed to the next.
- A job uses the BOM version that is valid on its start day, unless a person chooses another.
- Every line has its own shifts and calendar. The planner uses the line that can finish first, unless a person chooses one.
- Parts for the whole job leave the stock when its first step is finished.
- A job made for certain orders (the "For" field) serves those first. Other orders get only what is left over.
- A released job leaves parts in stock to an order that needs them earlier than the job can start.

## Detailed schedule

- On the schedule a line does one job after another, within its hours. A job waits until its line is free. Everywhere else a busy line is only reported as over capacity, so dates there can be earlier.
- Moving a job sets the first day it may start, and its line. It still waits for its parts and for free hours. The whole job moves: its later steps follow in order.
- The job moved last goes in front of the others on its day. The others make room.
- A line can only be swapped for one that does the same work.
- Moving a proposed job makes it a real job when the schedule is saved. That needs the right to create jobs; moving open jobs is open to production and planning.
- A job with pieces at a subcontractor cannot be moved.
- Every move shows which orders get later or earlier before anything is saved. If the plan changed since, saving is refused.

## Rules the cost follows

- Landed cost is goods + freight + insurance + duty + fees, depending on the delivery terms (EXW to DDP). Import KDV is shown and left out of the cost.
- Fees are per shipment and spread over the quantity that would really be ordered.
- Actual job cost uses hours worked and each employee's monthly cost. Parts are costed at the prices of the day they leave the stock.
- Subcontracted work is part of the job cost: every piece that comes back is charged, spoiled ones too, at the price and exchange rate of the day it was sent.
- Stock and time entries cannot be changed, only corrected with a new entry. Prices, BOM lines, wages and rates have validity dates.

## Departments and full cost

- A department makes products (production), helps production (support) or runs the company (management). Each one is a cost centre. Only production departments have work centres and make products.
- Bills without a purchase order or a subcontractor are booked to one or more departments, without VAT. Bills for an order are in the product cost already. A bill for parts or a machine is marked "Not an expense", because parts are counted when used and a machine through its depreciation.
- Wages of support and management come from the employee records, without the hours they worked on jobs. Do not enter them again as an expense. Production wages reach the products through the hours on jobs.
- Support costs go to production departments by percentages that add up to 100, valid from the first day of a month. A support department without percentages is shown as not shared.
- Overhead is an amount for each hour of work, set for each production department. The ERP suggests it from full months: what was spent less what the machine rate charged, divided by the hours on jobs. A second suggestion assumes that the lines are full. Only finance or an administrator can approve a rate, and it counts from its first day. A department without a rate uses the percentage in the company details.
- A job keeps the planned cost of the day it was created. Another quantity or parts list makes a new one, another day or line does not. Jobs from before this was added have none, so they are compared with today's cost, without reasons.
- Production can correct the parts really used. Extra parts leave the stock, and parts that were left go back.
- The reasons for a difference are material price, material use, hours, pay, machine, subcontractor, overhead and scrap. Together they are the actual cost less the planned cost of the good pieces.
- The profit of a product, customer or order is its sales less product cost, delivery and a part of the management costs in proportion to the sales. The product cost comes from the finished jobs of the order, and from price lists and rates where there are none. The list says which.
- Net profit is the total of these less two costs that belong to no order: production and support costs that reached no job, and idle wages in production. Idle wages are the pay for hours that nobody entered on a job. Overtime is paid on top, so it does not fill them. Hours that are not entered count as idle, so enter all hours. Late delivery penalties and cancellation charges are not included.
- An employee who changes department takes the earlier months along in these reports.
- These figures do not create accounting entries.

## Cost simulation

- It uses the same rules as a quote, with other rates, suppliers or prices. Without a change it gives the same cost and margin as the quote. Nothing is saved.
- Parts are costed at the price of buying them now, not at the price paid for what is in stock.
- A typed purchase price replaces the whole price list of that part, and the general change of purchase prices does not touch it. A part without a supplier is taken as delivered to our door at the typed price.
- The freight change covers freight, origin charges and forwarding fees on purchases. Customs broker fees stay. The overhead change moves the hourly overhead rates. Where a department uses the percentage, overhead also follows labour.
- An exchange rate also changes the revenue when the quote is in that currency.
- Only roles that may see costs can open it. Price lists are shown only to roles that may see purchase prices.

## Orders, invoices and despatch notes

- Cancelling an order, fully or partly, needs a reason. Parts bought for that order are proposed as charges. Sales can change the list, and Finance checks it before it becomes an invoice.
- Shipping an order takes it out of stock and writes an e-İrsaliye in one step. An order may leave in parts: each delivery has its own e-İrsaliye and its own invoice, and the rest stays in the plan. Undoing one delivery leaves the others. What has not left yet can still be cancelled.
- e-Fatura, e-Arşiv and e-İrsaliye files follow UBL-TR 1.2. Numbers have no gaps, and the number of a cancelled document is never used again.
- **Nothing is sent to the tax office yet.** To connect an integrator, write a class for `IEDocumentGateway` and choose it with the setting `EDocuments:Provider`.
- Before real use, an accountant must confirm the KDV rates (also on cancellation charges), the document series and the export details.

## Money owed

- Balances are worked out from invoices, supplier bills and payments. They are not stored, so they cannot drift.
- A payment can settle several invoices, part of one, or one in another currency. What is left stays as an advance.
- Payments are never changed or deleted, only cancelled with a reason. The invoices they settled open again.
- These are records. Nothing here moves money at a bank.

## Warehouses, shelves and counts

- Every piece lies in one place: a shelf, or "no shelf" in a warehouse. The plan looks at the total stock, not at the place.
- Received and finished goods go to the usual place of the item. Goods are taken from there first, and batches oldest first.
- A transfer changes only the place. It has a number and appears in the stock movements. It does not write an official e-İrsaliye.
- A count compares what was counted with the record at the moment of counting. Finishing it enters the differences. If stock moved from that place afterwards so that the difference no longer fits, the line must be counted again. Lines left empty do not change.
- A warehouse or shelf can only be closed when it is empty.

## Subcontracting (fason)

- Only the step whose turn it is can be sent out, in one or several parts. If it is the first step, the parts leave the stock when the work is sent.
- Pieces at the subcontractor belong to the job. The step is done when all of them are back.
- What came back waits under Money owed for the subcontractor's invoice.
- The printed slip is not an official document. An e-İrsaliye for the goods must be issued separately.

## BOM versions

- A version is a full parts list with a first day. It ends the day before the next one starts.
- Changing a part of a version that was used, or that has begun before today, starts a new version from today. Jobs that exist keep theirs.
- A version nobody used and that has not begun before today can be changed or deleted. New versions start today or later.

## Purchase requests and approvals

- A request lists parts. Suppliers' offers are compared by landed cost and by arrival if ordered today. An offer must cover every part of the request.
- The company sets the amount from which purchases need approval. Empty means never. Below it, buyers order freely.
- From that amount on, the goods value in TRY must be within the approval limit of the person who decides. A buyer whose own limit is enough needs nobody else. Administrators have no limit.
- An offer past its last day cannot be chosen or ordered. Every decision stays on record.

## Sales forecast

- The forecast of a month includes the orders of that month. Orders use it up, so nothing is counted twice.
- For what is left, the plan proposes only bought parts whose lead time, transport and customs together take at least as long as the company's limit (30 days unless changed), and only if they can still arrive in time. It makes no jobs.
- Customer orders always come before the forecast.

## Quality, batch and serial numbers, returns

- A stock card says whether the item gets batch numbers, serial numbers or none, and whether it is checked on arrival or after production.
- Goods waiting for a check cannot be used or shipped. The planner still counts them as stock.
- The history of a number shows its supplier shipment, the job that used it and the order it went to. Links between parts and finished products are per job, not per single bicycle.
- Returned goods wait for a check too, and are not planned as stock until they pass. Finance decides on the credit.
- Before real use, an accountant must confirm how return invoices and their KDV are recorded.

## Sales prices

- An item can have prices in several currencies, for everyone or for one customer, from a quantity and with dates. A customer's own price goes first, then the asked currency. If only another currency has a price, it is converted at the day's rate.

## Machine maintenance

- Regular maintenance is due after some days, some running hours, or whichever comes first. Its hours, and those of a breakdown, are taken from the line in the production plan. The effect on customer orders is shown before saving.
- Running hours are the planned hours of finished sub-jobs, not a meter reading.

## Customer relations

- Tickets can be linked to an order, a return and a serial or batch number. A number is only accepted for the customer who received it.
- Contacts are personal data. They can be deleted, and the log never holds their names, phones or emails.

## Accounting

- Invoices, bills and payments become suggested entries on the Turkish uniform chart of accounts. Finance reviews and enters them. If a document is cancelled or changed, the correction is suggested. The database refuses to change an entry, or to keep one that does not balance.
- What each customer and supplier owes always equals the money screen, because those accounts cannot be typed by hand.
- Closing a month works out materials used, cost of production and of sales, currency differences, KDV and advances, then locks the month. Stock is valued at the calculated cost of the last day.
- Wages, depreciation, rent and bank costs are typed by hand.
- **These are not official books.** There is no e-Defter and no year-end closing, and entry numbers are not official journal numbers. An accountant must confirm the accounts and the method before real use.

## Excel import

- One file is all or nothing: with one problem, nothing is saved. The preview does the full work and takes it back, so it shows what will happen.
- Known codes are updated, new ones added, nothing is deleted. An empty cell keeps the present value.
- Stock is loaded as a count, so the difference becomes a stock movement. A changed price ends the old one and starts a new one. Changed parts lists get a new version from today when the present one was in use, as on the screens.
- A number typed as text that can be read in two ways, such as `1.250`, is refused, not guessed.
- Only administrators can import. [How to move your data](migrate.md)

## Barcodes

- Labels are PDFs. The scan page works with a hand scanner, typing, or a phone camera. Browsers allow the camera only over https (or on localhost).

## Dashboard

- The first page after signing in. Everyone sees late orders, the next deliveries and shipments, and the load of the lines.
- Other work that needs attention appears only for roles that can act on it, for example overdue payments for finance and parts to order for supply chain and planning.
- Red means something is or will be late. Yellow means something is waiting. Sales figures are shown only to roles that may see costs.

## Reports

- Sales are delivered orders before KDV. A delivery is on time when it is at the customer by the promised day; a supplier shipment is measured against the first confirmed date.
- Only roles that may see costs can open the reports, and each figure follows the same permissions as its own page.

## Log

Every sign-in and every add, change and delete is written with who, when, and the old and new values. The database refuses to change or delete log entries.
