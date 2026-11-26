<div align="center">
  <img src="assets/Cyber_Ghost_Admin_with_Holographic_Terminal_1_40.webp" alt="Ghostly Admin Mascot" width="220" />
  <h1>Ghostly Admin</h1>
</div>
Native WinUI 3 desktop app for the Ghostly Gallery. The app uses native WinUI controls and Windows file/folder pickers. It does not embed the localhost web publisher or require Node.js.

## Features

- Dashboard reads the live Gallery catalog.
- Publish one asset with category, title, aesthetic, style, tags, and colors. There is no description field.
- Bulk publish accepts a selected folder or multiple photo files. Each queued title is editable before upload.
- Collection package mode accepts ZIP files and adds `collection`, `collectionId`, `package`, and `packageId` metadata so the public Gallery lists packages in its Collections & packages view.
- Published assets and packages can be searched, edited, and removed from the public catalog. Removing an item leaves its file in GitHub for recovery.
- Repository token/settings are protected with current-user DPAPI.
- The local access-code session expires after three calendar months.
- PostHog settings support US, EU, and custom HTTPS hosts. The dashboard can query pageviews, visitors, downloads, favourites, asset views, searches, filters, and collection views for 7, 30, or 90 days.

## Build

Requirements: Windows 10 1809 or later, .NET 10 SDK, Windows App SDK tooling.

```powershell
dotnet restore .\GhostlyAdmin.slnx
dotnet build .\GhostlyAdmin.slnx -c Release -p:Platform=x64 -p:WindowsPackageType=None -p:EnableMsixTooling=false
```

Run `bin\x64\Release\net10.0-windows10.0.26100.0\win-x64\GhostlyAdmin.exe`. In Settings, use a fine-grained GitHub token scoped to `Willy-William10/Ghostly-Gallery` with Contents read/write access. The app writes asset files and `data/assets.json` directly through GitHub's Contents API.

The current Gallery catalog is a JSON array at `data/assets.json`. Its Collections & packages view includes records that have a collection or package field. The app keeps this record shape and adds no upload description. Gallery event metrics require the public site to send matching events to the configured PostHog project.

No asset has been published as part of building or testing this app. MSIX packaging and a clean-install check have not been run.
