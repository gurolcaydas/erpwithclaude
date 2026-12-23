# Contributing

## Set up

You need .NET 10, Node 22 and PostgreSQL 16. For the database, Docker is enough:

```
docker run -d --name erp-dev-db -p 127.0.0.1:5432:5432 -e POSTGRES_USER=erp -e POSTGRES_PASSWORD=erp -e POSTGRES_DB=erp postgres:16-alpine
```

Run the server and the screens in two terminals:

```
ConnectionStrings__Erp="Host=localhost;Database=erp;Username=erp;Password=erp" Demo__Password=choose-one \
  ASPNETCORE_ENVIRONMENT=Development ASPNETCORE_URLS=http://localhost:5080 dotnet run --no-launch-profile --project src/Erp.Api
```

```
cd web && npm install && npm run dev
```

## Before you open a pull request

```
dotnet test tests/Erp.Tests      # drops and rebuilds the database erp_test
cd web && npm run build          # checks the types too
```

GitHub runs both on every pull request, and also starts the ERP with `start.sh`.

- **Calculations** belong in `src/Erp.Core` and need a test with numbers checked by hand.
- **Texts** go into both `tr.json` and `en.json` in `web/src/i18n`, never into the code.
- **New actions** need a permission check on the server. Hiding a button is not enough.
- **Database changes** need a migration: `dotnet tool restore`, then `dotnet ef migrations add Name --project src/Erp.Api`.
- **Changed a rule?** Update [docs/rules.md](docs/rules.md). Add what users will notice to [CHANGELOG.md](CHANGELOG.md).
- Use invented companies and people in tests, sample data and pictures. Never commit `.env` or real customer data.
