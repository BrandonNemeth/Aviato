# Aviato


---

## Table of contents

- [Prerequisites](#prerequisites)
- [Get the code](#get-the-code)
- [Install dependencies](#install-dependencies)
- [Spotify developer app & OAuth redirect URI](#spotify-developer-app--oauth-redirect-uri)
- [Configuration (secrets / environment)](#configuration-secrets--environment)
- [Database: migrations & local SQLite file](#database-migrations--local-sqlite-file)
- [Run the app](#run-the-app)
- [Troubleshooting](#troubleshooting)
- [Project notes & suggestions](#project-notes--suggestions)
- [License](#license)

---

## Prerequisites

- .NET 8 SDK or later (install from https://dotnet.microsoft.com/)
- Entity Framework Core CLI (recommended). If you don't have it, install:
```bash
dotnet tool install --global dotnet-ef
```

---

## Get the code

Clone the repository and open the project directory:

```bash
git clone <https://github.com/BrandonNemeth/Aviato.git>
cd Aviato
```


---

## Install dependencies

Restore the NuGet packages used by the project:

```bash
dotnet restore
```

---

## Spotify developer app & OAuth redirect URI

Aviato uses Spotify OAuth to access user top tracks. You must register an app on the Spotify Developer Dashboard and configure its Redirect URI(s).

- In the Spotify Developer Dashboard, add a Redirect URI that exactly matches the one your local app will use (including scheme, host and path).
- Common local development redirect URIs used by this project:
  - `https://127.0.0.1:5234/signin-spotify`
  - (If you run the app on a different port, update the port in both Spotify dashboard and your app settings)

Important: Spotify requires the redirect URI to match exactly. If you use `localhost` vs `127.0.0.1`, or a different port/path, update the dashboard accordingly.

---

## Configuration (secrets / environment)

The application needs your Spotify credentials (Client ID and Client Secret). Provide them via .env .



---

## Database: migrations & local SQLite file

The app uses SQLite to persist saved song records. To set up the local database:

1. Ensure EF CLI is installed (see Prerequisites).

2. Create the initial migration (only necessary if migrations are not yet created locally):

```bash
dotnet ef migrations add InitialCreate
```

3. Apply migrations to create the SQLite database:

```bash
dotnet ef database update
```

This will create a `spotifydata.db` file in the project directory (or where the project is configured to place it).

If you want to regenerate the database from scratch (destructive):

```bash
rm spotifydata.db
dotnet ef database update
```

Database table overview
- `SongRecords` (example columns):
  - `Id` (int, PK, autoincrement)
  - `UserName` (string) — authenticated user name
  - `SongName` (string) — top track title
  - `Artists` (string) — primary artists
  - `SpotifyUrl` (string, optional)
  - `RetrievedAt` (datetime) — when the record was saved

---

## Run the app

Start the application:

```bash
dotnet run
```

By default the development server listens on HTTPS. If the project uses the loopback address, you may see something like:

- `https://127.0.0.1:5234`

(If the port differs for you, the CLI output will show the actual listening URLs.)

---

## Useful URLs while developing

- App root (example):
  - `https://127.0.0.1:5234/`
- Spotify sign-in / callback:
  - `https://127.0.0.1:5234/signin-spotify`
- Top song view (after login):
  - `https://127.0.0.1:5234/SpotifyAuth/TopSong`
- Saved records list:
  - `https://127.0.0.1:5234/Records/Index` (if present in this project)

---

## Troubleshooting

- Error: “No executable found matching command dotnet-ef”
  - Install the EF CLI tool:
    ```bash
    dotnet tool install --global dotnet-ef
    ```

---
