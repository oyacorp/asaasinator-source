# aSaaSinator: social posts and analytics

Status as of Saturday, December 5, 2026. Posts are anonymous, from the project accounts. Nothing here contains credentials.

## What was posted where

| Platform | Account | Status | Link |
| --- | --- | --- | --- |
| X, thread of 3 | @asaasinator_os | Posted Dec 5, 2026, about 19:25 IST | https://x.com/asaasinator_os/status/2129265878252564781 (post 2: https://x.com/asaasinator_os/status/2129265880148156759) |
| Reddit r/SideProject | anon account | Not posted. Reddit flagged the account as automated and asks for a human check. Needs a manual verification first. | none |
| Hebrew dev groups (WhatsApp/Telegram) | none | Not posted. Cannot be done by the bot. Paste by hand, one group at a time, first line worded a little differently. | none |
| Reddit r/LocalLLaMA | anon account | Planned Dec 7, 2026. Blocked by the same Reddit check. | none |
| Show HN | none | Planned Dec 8, 2026. Text must be written by hand, and only if the download link is public. | none |

## Source flags (?src=)

Add `?src=NAME` to every link you share. The site reports NAME as the traffic source. Apps like Telegram send no referrer, so without the flag their visits show as "direct".

| Where | Link to use |
| --- | --- |
| X | https://asaasinator.oyacorp.com/?src=x |
| Telegram | https://asaasinator.oyacorp.com/?src=telegram |
| Hebrew groups (WhatsApp or other) | https://asaasinator.oyacorp.com/?src=heb-groups |
| Reddit r/SideProject | https://asaasinator.oyacorp.com/?src=reddit-sideproject |
| Reddit r/LocalLLaMA | https://asaasinator.oyacorp.com/?src=reddit-localllama |
| Show HN | https://asaasinator.oyacorp.com/?src=hn |

Use a new short lowercase name (letters, digits, dot, dash, underscore, up to 40 characters) for any other place. Visits with a real referrer (for example reddit.com) show up on their own.

Test visits tagged `test` and `gatest` (Dec 5, 2026) are in both tools and can be ignored.

## Where the analytics live

- GoatCounter, no cookies: https://asaasinator.goatcounter.com . The source shows under "Top referrers". Login is the th3.sniff Google address; the password is in the vault as "GoatCounter asaasinator (th3.sniff)".
- Google Analytics 4, sets cookies, property "asaasinator.pages.dev", measurement ID G-K4KZD1BB1Q: https://analytics.google.com/analytics/web/#/a418756121p567550300/reports/intelligenthome . Sign in as th3.sniff. The `src` flag is sent as `utm_source` with `utm_medium=social`, so look under Reports, Acquisition, Traffic acquisition, session source. GA data can lag by hours.
- Both snippets are in the `<head>` of the site's index.html. The site is served from the Cloudflare Pages project `asaasinator`.
- No consent banner on the site. GA sets cookies, so add one if EU visitors matter.

## Post texts

### X thread (as posted)

1/ aSaaSinator: type one sentence, get a working app generated on your machine. Instead of another SaaS subscription. Early proof of concept, free pre-alpha, FOSS beta.

2/ Local models by default (ollama), or bring your own key for a stronger one. There is also an AI/OS flavour on Debian that boots straight into the shell. It only simulates the early stage of an AI OS, it is not a real one.

3/ Free beta, committed to full open source (AGPL), no date yet. Sign up and get the download link: asaasinator.oyacorp.com/?src=x . Harsh feedback welcome.

### Hebrew dev groups (paste by hand, link with ?src=heb-groups)

שלום חברים 👋
בניתי הוכחת היתכנות בשם aSaaSinator: כותבים משפט אחד, ומקבלים אפליקציה שנוצרת במקום ורצה אצלכם על המחשב. במקום עוד מנוי ל-SaaS.
מודלים מקומיים כברירת מחדל, ואפשר להביא מפתח משלכם למודל חזק יותר. יש גם גרסת AI/OS על בסיס Debian שעולה ישר לתוך המעטפת.
זה שלב מוקדם מאוד (פרה-אלפא) והוא מדמה את תחילת הדרך ל-AI OS, לא מערכת הפעלה אמיתית. בטא חינמית, ואנחנו מתחייבים פומבית לקוד פתוח מלא (AGPL), בלי תאריך עדיין.
ההודעה נשלחה על ידי בוט, אבל זה לא ספאם. דרך "צור קשר" באתר מגיעים למפתח אנושי.
הרשמה לבטא וקבלת קישור להורדה: https://asaasinator.oyacorp.com/?src=heb-groups
ביקורת קשה מתקבלת בברכה.

### r/SideProject (planned, link with ?src=reddit-sideproject)

Title: I built a proof of concept where you type one sentence and get a working app, instead of paying for another SaaS

Hi all. I built aSaaSinator, a desktop shell where you describe an app in one sentence and it generates it on the spot and runs it locally. The apps are small sandboxed HTML/JS packages saved in a local registry, pulling data from open web sources.

It uses local models by default (ollama), or you can bring your own key for a stronger model. There is also an AI/OS flavour on Debian that boots straight into the shell.

It is very early (pre-alpha) and only simulates the first stage of an AI OS. My bet is that the value moves from software to data sources and the actions you can take on them. This is my attempt to test that.

Free beta. Signing up gives you the download link right away: asaasinator.oyacorp.com/?src=reddit-sideproject . Source is committed to be fully open (AGPL), release date not set. Honest feedback welcome, especially on what breaks.

### r/LocalLLaMA (planned Dec 7, 2026, link with ?src=reddit-localllama)

Title: How usable is a local ollama model as the engine for a prompt-to-app desktop shell on an average PC?

I am building aSaaSinator, a shell that turns one sentence into a small sandboxed HTML/JS app, with local models by default via ollama. The hard part is getting a chatty non-coding model to return clean JSON without prose leaking into generated apps. I use a raw-JSON system prompt, JSON mode where supported, and a fence-stripping parser, but strict schema validation is still missing.

Questions: which small models (under ~8B) give you the most reliable structured output for code generation? Any tricks beyond JSON mode and grammar-constrained decoding? What are realistic expectations on CPU-only machines?

It is a free pre-alpha, download after signup at asaasinator.oyacorp.com/?src=reddit-localllama if you want to try it and tell me where it falls over.

### Show HN (planned Dec 8, 2026, link with ?src=hn)

Title: Show HN: aSaaSinator, type a sentence, get a local app (pre-alpha proof of concept)

First comment: I built this to test a thesis: as AI takes over workloads, software UI matters less and data sources plus actions on them matter more. aSaaSinator is a C#/.NET + Photino desktop shell that generates small sandboxed apps from one sentence, using local models by default (ollama) or your own API key. There is a Debian-based AI/OS image that boots into it. It simulates the early stage of an AI OS and is not one. Free beta, signup gives the download link (asaasinator.oyacorp.com/?src=hn). Source is committed to AGPL, no date yet. Rough edges expected, feedback welcome.

Note: HN dislikes signup walls, so make the download links public before posting.
