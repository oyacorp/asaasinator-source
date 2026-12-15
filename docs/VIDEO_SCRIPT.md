# Tutorial video — narration script

> MP4 generation via the hosted video model was blocked by insufficient credits. The narration and scenes are delivered as a self-contained animated page with browser text-to-speech at [tutorial/tutorial.html](tutorial/tutorial.html). This script is the source of truth for recording a proper MP4 later.

**Title:** Your first aSaaSinator app (and a logged-in site)
**Audience:** someone who has never seen the code
**Length target:** ~90 seconds

---

## 1. Open and orient (0:00–0:12)

**Visual:** The app opens. Light, browser-style interface. Camera pushes in on the top navbar and three tabs.

**Narration:**
> "Welcome to aSaaSinator. Think of it as a small app factory on your desktop. Along the top is one address box: type a web address and you get a browser tab; type an app name and you open a saved app. The three tabs are Workbench, App Store, and Browser."

## 2. Create a first app without a key (0:12–0:38)

**Visual:** Workbench tab. Cursor clicks the green **Try a test app (no key)** button. Prompt fills itself. Model dropdown shows the test builder. App generates and mounts; cards render.

**Narration:**
> "You do not need an API key to try this. Click **Try a test app (no key)**. aSaaSinator picks a safe offline model, writes a prompt, and builds a complete micro-app — HTML, styles, JavaScript and a data strategy. Watch the workspace: the app appears without the shell ever reloading. If it declares a data source, the fetch happens in C-sharp, so browser CORS never gets in the way."

## 3. Save, export, reopen (0:38–0:58)

**Visual:** User types `my-first-app` in **Save as app URI**, clicks Save, then Export. The URI appears. Import button shown.

**Narration:**
> "Give it a name and press Save. It becomes `asaasinator slash slash my-first-app dot faketld` — a private, reusable address you can type into the top bar any time. Export downloads the whole app as a small `.asaapp` file, so you can ship it as an example or import it on another machine."

## 4. One login path (0:58–1:18)

**Visual:** Browser tab selected — calm light-blue tab with a session dot. Address bar receives `https://example.com`. A simple sign-in page appears; user enters credentials (no real secrets shown). Then back to Workbench, data from the logged-in site rendered.

**Narration:**
> "Now the browser tab. It looks like a normal browser, and it is — JavaScript and logins work. Sign in to a site you own or are allowed to use. aSaaSinator keeps that private profile between launches, so you do not sign in every time. If you need to scrape an authenticated page from an app, open **Advanced** and optionally add a session header. Clear saved logins there when you are done."

## 5. Close (1:18–1:30)

**Visual:** Workbench with mounted app, status "Data ready", then GitHub issues link.

**Narration:**
> "That is the whole loop: pick a model, describe an app, mount it, save it, and reuse a logged-in site when you need one. The how-to guide and support links are in the docs folder. Happy building."

---

## On-screen text overlays (no narration)

- "http(s) → web tab · anything else → saved app"
- "No API key needed for the test builder"
- "Saved as asaasinator://my-first-app.faketld"
- "Logins remembered · clear from Advanced"
