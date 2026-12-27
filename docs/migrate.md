# Moving your data into the ERP

For a company that moves from another program, or from its own spreadsheets. [Türkçe](veri-tasima.md)

Your data goes into one Excel file. The ERP checks it, shows what would change, and saves only when every row is in order.

> This is a prototype. Try the move with a copy of your data and keep your old system running. Do not put real business data on a computer that others can reach.

## What can be moved

| Your data | How |
|---|---|
| Departments, suppliers with their transport, parts, bills of materials, purchase prices, general sales prices, stock | Excel file |
| Exchange rates | **Records > Exchange and hourly rates**, before the Excel file |
| Customers, prices for one customer, employees, work centres, lines and shifts | **Records**, by hand |
| Production steps and pictures of parts | **Stock cards**, by hand |
| Open customer orders | **Orders**, by hand |
| What customers and suppliers owe on the first day | **Money owed**, by hand |
| Open purchase orders | Cannot be copied with their old number and date. Order the proposed purchase in **Supply**, then set the date with **Change date**. |
| Old orders, invoices, stock movements and accounting entries | Not moved. Keep the old system, or a copy of it, so that you can look them up. |

## 1. Start without the sample factory

The ERP normally starts with an invented bicycle factory. For your own data, start it empty.

**This deletes everything already entered in the ERP on this computer.** If you need any of it, [make a backup](#backup) first.

- **Mac and Linux:** run `sh start.sh empty` and type `yes`.
- **Windows:** write `START_WITH=empty` in the file `.env`, then run `docker compose down -v` and `docker compose up --build --detach`.

Sign in as `admin@demo.local` with the password from `.env` (`erp-test-2026` unless you changed it). Only this user exists. Then:

1. Enter your company under **Records > Company details**.
2. If you buy or sell in a foreign currency, enter its rate under **Records > Exchange and hourly rates**.

## 2. Get the lists out of your old system

Most programs can save a list as Excel or CSV. You need:

- the stock or item list, with units
- the bills of materials (recipes), with quantities
- the supplier list
- the latest purchase prices, and the sales price list
- the stock on hand

If a list is a CSV file, do not open it with a double-click, because Excel then drops the zeros of codes such as `00123`. Use **Data > From Text/CSV** and set the code columns to **Text**.

## 3. Clean the lists

This step decides how well the ERP works, so do it before you copy anything.

- **One code for each part.** Merge duplicates. The same code must be used in the parts, the bills of materials, the prices and the stock.
- **Leave out what you no longer use.**
- **Everything you stock is a part:** raw material, bought parts, sub-assemblies and finished products.
- **One stock unit for each part.** Bills of materials and stock use it. If you buy in another unit, fill in the purchase unit and how many stock units it contains.
- **Units** can be adet, set, çift, m, m², m³, kg, g or l.

## 4. Fill in the Excel file

In the ERP open **Records > Excel import** and choose **Download Excel template**. Its first sheet explains every column. To see a filled example, run the ERP with the sample factory and choose **Download with the data in the ERP**.

Copy your columns into the sheets with **Paste Special > Values**, so that the format of the cells stays. Do not rename the sheets or the column titles.

| Sheet | What to know | Often called |
|---|---|---|
| Departments | Every part you make needs a production department. The type is production, support or management. | Section, division |
| Suppliers | Transport and transit days are needed. For sea and air, write the supplier in two rows. | Vendor, current account |
| Parts | The type is **Made here** or **Bought**. | Item, material, stock card |
| Bill of materials | One row for each part of a product. A wheel in a bicycle is one row, and the parts of the wheel are rows of the wheel. | Recipe, product tree |
| Purchase prices | Without VAT, for one purchase unit. The lead time does not include the transit days. | Supplier price list |
| Sales prices | Without VAT, for one stock unit. | Price list |
| Stock | The total of all shelves and warehouses. Write each part once. | Stock on hand, count |

Sheets you do not need can stay empty.

**Try it small first.** Take one product with all its parts, load it, and look at the result. Then fill in the rest.

## 5. Check and save

1. Choose your file under **Records > Excel import**. Nothing is saved yet.
2. If there are problems, the ERP lists the sheet, row and column of each one. Correct them in Excel, save, and choose the file again.
3. When the file is in order, compare the number of new records with your own lists.
4. Press **Save to the ERP**.

How it works:

- **All or nothing.** With one problem, no row is saved.
- **You can load again.** A known code is updated, and an empty cell keeps what the ERP has.
- **Nothing is deleted.** A row that you remove from the file stays in the ERP. Remove it on the screen.
- A changed price is valid from today, unless you fill in the start. A changed bill of materials is always valid from today.
- A file can have 10 MB and 50,000 rows. A bigger one can be loaded in parts, in the order of the sheets.

## 6. Complete it on the screens

1. **Records > Departments and lines:** your work centres, lines and shifts, with their hourly rates under **Exchange and hourly rates**.
2. **Stock cards:** the production steps of each product you make. Without them the plan does not know how long production takes, and the labour cost is missing.
3. **Records:** customers and employees.
4. **Orders:** the open customer orders.
5. **Money owed:** open balances of customers and suppliers.
6. **Users:** an account with the right role for everyone who works with it.
7. **Costs:** book bills and other expenses to departments, share the support costs, and approve an hourly overhead rate.

## 7. Check the result

- Open three products you know well. Are the parts and quantities of the bill of materials right?
- Is their cost close to what you expect? If it is far off, look at the units first, then at the prices and the exchange rate.
- Compare the stock of ten parts with the shelf.
- Look at the purchases proposed in **Supply**. Something surprising usually means a wrong lead time, unit or stock.

## 8. The day you switch

Load the master data days before, and the stock last:

1. Stop goods movements. Finish the open jobs, or put their unused parts back on the shelf.
2. Count the stock.
3. Load a file that contains only the **Stock** sheet. The ERP records the difference.
4. Enter the orders and balances that are still open that day.
5. From then on, enter movements only in the ERP.

An accountant must agree on the day, the opening balances and what the old system still has to report.

## Backup

The ERP makes no backups by itself. Make one before each big load, in the folder with `compose.yaml`:

```
docker compose exec -T db pg_dump -U erp -Fc erp > backup.dump
```

On Windows use the Command Prompt (`cmd`) for this, not PowerShell.

To go back to it, **which deletes everything entered since**:

```
docker compose stop erp
docker compose exec -T db pg_restore -U erp --clean --if-exists -d erp < backup.dump
docker compose start erp
```

The file contains all your business data. Keep it somewhere safe.

## Common problems

**`1.250` is not a usable number**
The cell is text, and it could mean 1250 or 1.25. Format the column as a number in Excel and correct the values.

**Excel turned this text into a date**
A code such as `1-2` became 1 February. Format the column as Text and type the code again.

**This code is neither in the file nor in the ERP**
A bill of materials, price or stock row uses a code that is not in the Parts or Suppliers sheet. Often it is a typing error or a missing zero at the start.

**This item is in use, so its unit cannot change**
Stock and bills of materials are written in the old unit. Create a part with a new code instead.

**There is no exchange rate for this currency**
Enter the rate under **Records > Exchange and hourly rates**, then choose the file again.
