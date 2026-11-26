<div align="center">
  <img src="assests/Cyber-Ghost.webp" alt="Ghostly Admin Mascot" width="220" />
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

