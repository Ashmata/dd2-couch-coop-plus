# Security

DD2 Couch Co-op+ is a fan mod made by Ashmatonia Studios. Its encryption (key agreement, the sealed channel between phones and the game, and typed-code joining) has **not had an outside security review yet**. Reviews are very welcome.

## Reporting a problem

Please report security problems **privately**, not in a public issue:

- Use GitHub's **Report a vulnerability** button on this repository's **Security** tab.
- Or write to contactus@ashmatonia.com.

Include what you found, how to reproduce it, and which version you tested. We will reply as soon as we can and credit you in the release notes if you want.

## What is in scope

- The mod's code in `src/` (the hub, the encryption code, the web server inside the game, screen share).
- The phone page (`src/Plugin/Web/`).
- The relay code in `relay-go/` (the live relay) and `relay/` (the fallback), and the public relay at `play.ashmatonia.dev`.

Please do not run load or denial-of-service tests against the public relay, and do not access other players' games. Testing against your own local relay is fine: `relay-go/README.md` has how to run the live one (`relay/README.md` for the fallback Worker).

## Known limits

- Whoever controls the relay serves the phone page, so players trust the relay's operator for that page.
- The relay sees each device's internet address and when and how much is sent, but not the game messages.
- Each guest's internet address reaches the host's PC and its log file.
- On the same Wi-Fi, and with the two Advanced direct ways, the phone page arrives over plain http. Someone on that network could change the page as it loads and so read the link key. Game messages themselves stay encrypted.
- Screen share is peer to peer: the host and each watcher learn each other's public internet address.
