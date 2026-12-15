# Game Plan

Game Plan is an aSaaSinator AI/OS system app. It gives you a project map, a quick drawer for finding and finishing tasks, and a one-click way to open clean HTTPS links in the shell browser. A route is marked blocked until its upstream project is marked Done. The map and drawer use the same local data.

## Try the browser preview on Windows, macOS, or Linux

Unzip the source folder. In that folder, run `py -m http.server 8000 --bind 127.0.0.1` on Windows, or `python3 -m http.server 8000 --bind 127.0.0.1` on macOS/Linux. Then open `http://127.0.0.1:8000/game-plan-preview.html` in a current browser and choose **Try sample**. The browser preview uses storage local to that browser profile; use sample data only. Native tool launching is disabled in the browser preview. There is no Windows installer, packaged Windows app, or Microsoft Store build in this ZIP.

For the combined demo, open the drawer and type `guide outline`. **Done** updates the task on its island immediately; **Locate** returns to the island. Select **Find** on that project, then **+ Task** in the scoped drawer, type a title and press Enter. Close the drawer and you are still on the same island. Mark the upstream project Done to turn its dashed bridge into an open route.

## What came from each source

- **FlowPlan:** The World view gives boards stable polygon coastlines and colors. The canvas's live filter dims non-matches, and the rail locates objects. Game Plan brings over stable islands, dimming during search, and Locate, with actual dependencies represented as bridges. It leaves out freeform canvas editing, pan/zoom, landmass merging, nested servers and other object types, and access records or credentials.
- **Quiet Plan:** Its roadmap keeps search focused while rendering hits and reveals a one-line add inside each project. Game Plan uses a fixed search field, project scope and an inline Enter-to-add task row; future moves are easy to find without opening management screens. It leaves out the separate subject hierarchy, expandable roadmap, extra themes, and other product features. Quiet Plan itself is unchanged.

The two original HTML files are not included. Only Game Plan's own source and builds are in this ZIP.

## Try it on Debian AI/OS

From a copy of this directory, seed the package with the existing supported system-bundle mechanism:

```sh
sudo install -D -m 0644 game-plan.asaapp /usr/share/aios/system-apps/game-plan.asaapp
```

Relaunch aSaaSinator, then open **Game Plan** from the Hit List. On the current source mirror, use **Settings → App windows → Floating windows** before opening Game Plan. In the mirror's full-screen Tabs layout, the shell moves even existing built-ins into a hidden workbench, so the stage can look blank. This package does not change that shell behavior.

The existing app registry reads top-level `.asaapp` files from this directory at startup. It does not overwrite an app already registered under the same name. This candidate does not change ISO packaging by itself. The ordinary app import and App Manager are not equivalent system installs. No host, shared bridge, or Quiet Plan changes are needed to seed the package on Debian.

## Prove the handoff with sample data

1. Select **Try sample**, then **Field guide**. **Open Example project homepage** uses the existing shell browser. Its URL is human-only by default.
2. Open **Assistant handoff** and review the snapshot. It contains the selected project's task data but excludes the human-only link. If you choose to use a model, manually provide only the reviewed snapshot. For an offline test, use the sample proposal under **Proposal format**.
3. Paste the returned proposal or sample, choose **Review proposal**, then **Apply proposal**. Verify the task appears on the map, in the drawer, and after reopening the app. Changing the workspace makes an earlier proposal stale.
4. Change the project to **Read snapshot** to omit proposed actions; select **No access** to disable snapshots entirely. Links stay human-only unless individually included in the snapshot.

This is a manual, local proof of the snapshot/proposal shape, not an OS assistant account connection. The shipping floating assistant is a shell view; the app bridge does not expose Game Plan to a model or allow a model to apply changes. A human chooses whether to share text and whether to apply a proposal. The link's destination, when shared, confers no permission. There are no secret fields or credential APIs. Do not enter passwords, provider keys, login URLs, or other secrets in any field. This is not a confidential store. Free text cannot guarantee detection of secrets, and a clean-looking path may still name private material.

This package uses local app-scoped storage and the same privilege-1 `browserOpen` operation as the bundled Browser. It never sends snapshots, messages, or credentials by itself. It does not rely on direct SQLite access, elevated operations, or bypassing any host guard.

## Dev checks

From this folder:

```sh
python3 build.py --preview-html game-plan-preview.html
python3 build.py --check
node --test app.test.cjs
```

On Windows, `py` can replace `python3`.
