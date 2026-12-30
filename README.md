# Take-Leave – update package

Contains ONLY the files that are new or changed (same folder paths as your project).
`appsettings.json` is NOT included, so your settings are untouched.

## 1. Apply
1. Commit or back up your project first.
2. Copy the folders in this package over your project (`Controllers`, `Data`, `Models`, `Services`, `Views`, `wwwroot`, `Program.cs`) and allow overwrite.
3. Build -> Rebuild Solution.

## 2. Database (one migration)
Package Manager Console:
    Add-Migration AddInAppNotifications
    Update-Database
The migration should create ONLY the `Notifications` table.
The Notice tables already exist in your database, so nothing is created for them.
If Add-Migration shows anything else (drops or alters), stop and send it to me before running Update-Database.

## 3. Optional
Real links inside e-mails: add to appsettings.json
    "App": { "BaseUrl": "https://your-site.example" }
Without it, e-mails simply leave the link out (no broken yourdomain.com link any more).

## 4. Test checklist
- Register as a Student: LCID is required. Admin AND the chosen department head get a bell alert + sound.
- Approve the student (Admin dashboard or the head's dashboard) and log in as the student -> lands on Student dashboard.
- Student: Apply Leave -> "Send application to" shows the department, its head and the Admin. Pick a different department -> the head changes.
- That head and the Admin hear the sound; the head approves -> student is approved immediately, no balance deducted.
- Staff leave: head approves -> Admin gets "final approval needed"; Admin approves -> balance deducted once.
- Admin posts a Notice -> everyone in the chosen departments (students included) gets a bell alert.
- Student profile shows the LCID card (not the staff profile).

## 5. Sound / browser notes
Browsers block sound until you click once on the page. If a sound is blocked the bell panel says so;
any click on the page then enables it. "Enable desktop alerts" in the bell panel lets the operating
system play its own notification sound even when the browser tab is in the background.
Use "Test sound" in the bell panel to check your volume.
