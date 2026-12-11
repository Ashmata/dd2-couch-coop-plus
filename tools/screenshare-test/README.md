# Screen-share sound test (about 15 minutes)

**The question:** far-away friends watch the game through a screen share. When the host shares the
Darkest Dungeon II window from a browser, can the browser send **only the game's sound**? Or only
**the whole PC's sound**? Whole-PC sound would send a voice call back to the guests, so they hear an echo
of themselves.

**What you need:** the Windows gaming PC with Darkest Dungeon II, Microsoft Edge or Google Chrome (up to
date), Python for Windows (already on the PC), and a phone on the same Wi-Fi. Nothing gets installed and
nothing goes over the internet.

## Steps

1. **Start the helper.** In this folder (`tools/screenshare-test`), open a terminal and run
   `python serve.py`. It prints two addresses. If Windows asks whether Python may use the network,
   choose **Allow** (private networks).
2. **On the PC:** open **http://localhost:8765/** in Edge or Chrome.
3. **On the phone:** open the address the page shows under step 1 (looks like
   `http://192.168.1.20:8765/viewer`), turn the volume up, and tap **Start**.
4. **Check the link:** on the PC, press **Send test beep**. The phone should show a moving square and beep
   once a second. If it does not, see "If it does not connect" below.
5. **Start Darkest Dungeon II** in windowed or borderless mode, and get some sound going (the menu
   music is enough).
6. **Share the game:** back on the test page, press **Share the game**. In the share box:
   - pick the **Window** tab, then the **Darkest Dungeon II** window;
   - switch on the sound option under the list (it may say **"Also share application audio"**, or
     **"Also share system audio"**; note which one it says);
   - press **Share**.
7. **Listen on the phone:**
   - You should hear the game.
   - Now on the PC, play something in **another** app: a voice call in Discord, or a YouTube video in a
     different browser. Does the phone hear that too?
8. **Write it down:** in the "Copy the result" box at the bottom of the PC page, fill in the two lines
   (heard the other app yes/no, heard the game yes/no), press **Copy**, and paste it into the chat.
9. Optional, one minute: press **Compare: whole screen with sound**, pick the screen, switch on sound,
   and repeat step 7. This tells us what the fallback sounds like.

Stop the helper with **Ctrl+C** when done.

## Reading the result

| The share box said | Phone heard the other app? | Meaning |
|---|---|---|
| "Also share application audio" (or similar) | **No** | Game-only sound works. Screen sharing from the browser is safe with voice calls. |
| "Also share system audio" | **Yes** | Only whole-PC sound. Guests on a voice call would hear themselves. |
| No sound option on the Window tab | (no sound) | This browser cannot share window sound at all. |

The page also shows the **sound track name**. "System Audio" means whole-PC sound. The page's verdict
is a guess from what the browser reports; **the listening test is the real answer**.

## If it does not connect

- The phone must be on the same Wi-Fi as the PC (not mobile data, not a guest network).
- Windows Firewall: the first run should ask about Python; if you clicked away, run `python serve.py`
  again or allow Python under *Windows Security > Firewall > Allow an app*. Edge or Chrome may also need
  to be allowed on private networks.
- If the phone page loads but the picture never comes, try another phone or a laptop as the viewer.

## How it works (for the curious)

- `serve.py` (Python standard library only) serves the two pages and passes the WebRTC set-up messages
  between them. The picture and sound then go straight from the PC browser to the phone over the home
  network. No outside servers are used.
- The PC page is opened as `http://localhost`, which browsers treat as secure, so screen sharing is
  allowed. The phone only **receives**, and receiving WebRTC works over plain `http`, so no certificate
  is needed.
- Browsers hide their own network address in WebRTC behind a random `.local` name that some phones
  cannot look up; the helper adds a copy with the real address it saw.
- The share request asks for window-only sound with `windowAudio: "window"` (Chrome and Edge 141 and
  later; on Windows 11 this offers "application audio" where the browser supports it, otherwise it
  falls back to system audio). It also sets `systemAudio`, `restrictOwnAudio` (keeps the test page's own
  sound out) and `suppressLocalAudioPlayback: false` (you keep hearing the game on the PC), each only if
  the browser knows it. The report lists which of these options the browser actually read.
