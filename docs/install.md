# Installation

For trying the ERP on your own computer. [Türkçe](kurulum.md)

You need about 5 GB of free disk space and an internet connection for the first start.

## Mac

1. **Install Docker Desktop.** [Download it](https://docs.docker.com/desktop/setup/install/mac-install/) for your chip (Apple menu > About This Mac says Apple or Intel). Open the file and drag Docker to Applications.
2. **Open Docker** from Applications and accept its terms. Wait until it says it is running.
3. **Get the ERP.** On the GitHub page choose **Code > Download ZIP**. If it stays a .zip file in Downloads, double-click it.
4. **Start it.** Open Terminal, type `cd` and a space, drag the unpacked folder into the window and press Enter. Then run:

   ```
   sh start.sh
   ```

   The first start takes several minutes. The browser opens by itself when the ERP is ready.
5. **Sign in** as `admin@demo.local` with the password `erp-test-2026`.

## Windows

1. **Install Docker Desktop.** [Download it](https://docs.docker.com/desktop/setup/install/windows-install/) and keep the WSL 2 option selected. Open Docker, accept its terms and wait until it says it is running.
2. **Get the ERP.** On the GitHub page choose **Code > Download ZIP**, then right-click the file and choose **Extract All**.
3. **Start it.** Open the folder that contains `compose.yaml`, type `cmd` in the address bar and press Enter. Then run:

   ```
   copy .env.example .env
   docker compose up --build --detach
   ```

4. Open http://localhost:8080 and sign in as `admin@demo.local` with the password `erp-test-2026`. If the page does not open, wait half a minute and reload it.

## Linux

Install [Docker Engine](https://docs.docker.com/engine/install/) with the Compose plugin, download the repository and run `sh start.sh` in its folder. If Docker says permission denied, your user may not use Docker yet: see [Docker's steps after installation](https://docs.docker.com/engine/install/linux-postinstall/).

## Every day

| | Mac and Linux | Windows |
|---|---|---|
| Start | `sh start.sh` | `docker compose up --build --detach` |
| Stop, keep the data | `sh start.sh stop` | `docker compose stop` |
| Delete everything entered and go back to the sample data | `sh start.sh reset` | `docker compose down -v` |
| Delete everything entered and start empty, for [your own data](migrate.md) | `sh start.sh empty` | See [Moving your data](migrate.md#1-start-without-the-sample-factory) |

**Update:** download the new ZIP, unpack it and start it the same way. Your data stays, because Docker keeps it outside the folder. If you changed `.env`, copy your old one into the new folder first. Some updates change the database in a way that cannot be undone.

## Settings

They are in the file `.env`, which the first start makes from `.env.example`. Finder hides files that begin with a dot; press Command+Shift+. to see them.

| Setting | Meaning |
|---|---|
| `DEMO_PASSWORD` | Password of all demo users. Used only when the sample data is loaded, so a change needs a reset. |
| `START_WITH` | `sample` for the invented factory, `empty` for your own data. Used only at the first start, so a change needs a reset. |
| `DB_PASSWORD` | Password of the database. Stored at the first start, so a change needs a reset. |
| `ERP_PORT` | The number in `http://localhost:8080` |

Only your own computer can open the ERP. Do not change that: this setup has no https.

## If something goes wrong

**`command not found: docker`**
Docker is not installed, or it was never opened. Open Docker from Applications, wait until it says it is running, close Terminal and open a new one. `sh start.sh` also finds Docker when Terminal does not.

**`Cannot connect to the Docker daemon`**
Docker is installed but not running. Open it and wait until it says it is running.

**`cannot open start.sh` or `no configuration file provided`**
Terminal is in another folder. Go to the folder that contains `compose.yaml`. After unpacking, it is sometimes one folder deeper.

**`port is already allocated` or `address already in use`**
Another program uses 8080. Write `ERP_PORT=8090` in `.env`, start again and open http://localhost:8090.

**`password authentication failed for user "erp"`**
The database was made with another `DB_PASSWORD`. Put the old one back in `.env`, or reset if you do not need the data.

**The sign-in is refused**
The password is the `DEMO_PASSWORD` from the first start. If you do not know it, reset. After many wrong tries, wait a minute.

**Something else**
Run `docker compose logs --tail 50 erp` and open an issue with the lines it prints.

## Remove it

Run the reset command, then delete the folder. Docker Desktop can be uninstalled like any other program.
