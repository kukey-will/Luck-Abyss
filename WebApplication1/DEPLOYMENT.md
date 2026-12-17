# LUCK Abyss deployment

This project can run as a Docker container. The SQLite database and uploaded
portfolio images are stored under `/data` so they survive container
replacement.

## Run locally with Docker Compose

1. Install Docker Desktop or Docker Engine with the Compose plugin.
2. Copy `.env.example` to `.env` and replace the bootstrap admin password with
   a unique, long password. Keep `.env` private.
3. From this directory, run:

   ```sh
   docker compose up --build -d
   ```

4. Open <http://localhost:8080/>. The admin account uses the username and
   password configured in `.env`.

To stop the container without removing saved data, run
`docker compose down`. Do not use `docker compose down --volumes` unless you
intend to delete the database and uploaded images.

## Publish to a hosting provider

Choose a Docker-capable host that supports persistent volumes. Configure it to:

- build from this directory using `Dockerfile`;
- expose container port `10000`;
- mount a persistent volume at `/data`;
- set `ASPNETCORE_ENVIRONMENT=Production`;
- set `ConnectionStrings__Default=Data Source=/data/abyss.db`;
- set `Portfolio__UploadDirectory=/data/uploads`;
- set `BootstrapAdmin__Username`, `BootstrapAdmin__Email`, and a strong
  `BootstrapAdmin__Password` as private environment variables.

Use the HTTPS URL provided by the hosting service; a purchased domain is not
required. The host must terminate HTTPS. Back up both persistent volumes
regularly. Run one app instance unless the database and image storage are
moved to shared services that support multiple instances.

The local `abyss.db` file is intentionally excluded from the Docker image.
Deployment starts with a fresh database and does not copy local records or
uploads.

## Render

The `render.yaml` Blueprint defines a Docker web service named `luck-abyss` in
Singapore, with a 1 GB persistent disk mounted at `/data`. If the service name
is available, Render assigns `luck-abyss.onrender.com`. The Blueprint uses the
smallest paid web compute plan because Render persistent disks require a paid
web service. Render currently lists this compute plan at USD $7/month and disk
storage at USD $0.25/GB/month; verify current pricing and any additional charges
before creating the service.

This workspace keeps the ASP.NET project in the `WebApplication1` subdirectory.
Push the workspace to a private Git repository connected to Render, then create
a Blueprint from that repository and set its Blueprint path to
`WebApplication1/render.yaml`. Set
`BootstrapAdmin__Password` when prompted, then review and approve the plan.
Do not upload `abyss.db`, `.env`, or local uploaded files. The Blueprint does
not copy existing local records or images to Render.

### Approval email

The app sends an account approval message through the Resend HTTPS API. Create
a Resend account, verify the sender domain, and set these private environment
variables on the hosting service before approving accounts:

- `Email__ResendApiKey`
- `Email__FromAddress` (an address on the verified sender domain)
- `Application__BaseUrl` (the public HTTPS app URL; already set in the Render
  Blueprint)

Do not commit API keys. If email settings are missing or the provider rejects
the request, approval remains pending and the administrator can retry after
fixing the configuration. The notification includes the username and login
link, but never the password.
