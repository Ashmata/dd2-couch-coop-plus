# Design notes

These are the project's design notes, one page per part of the mod. They are working notes: written while each part was built and corrected as it changed, so they keep dates, measurements and the reasons behind decisions. Where a page and the code differ, the code is right.

New here? Start with `bridge.md` for how the parts fit together, then `protocol.md` for what the game and the phones say to each other.

## How the mod is put together

- [bridge.md](bridge.md): the co-op bridge that joins the rules, the game and the web server; what happens in one frame.
- [core-api.md](core-api.md): the rules core (`src/Core`): seats, who plays which hero, requests and decisions.
- [group-decisions.md](group-decisions.md): votes, ready checks and the tie-break dice: when they happen and how they look.

## Reading and steering the game

- [party-adapter.md](party-adapter.md): character sheets and the shared bag.
- [journey-adapter.md](journey-adapter.md): forks, encounters, the Inn, setting out and the region map.
- [combat-detail-adapter.md](combat-detail-adapter.md): what the fight inspector and the skill preview read.

## What the game and the phones say to each other

- [protocol.md](protocol.md): the controller protocol, versions 1 to 3, with the relay's lines.
- [protocol-addons.md](protocol-addons.md): the table extras: pings, dibs, wishlists, selling.
- [sealed-channel.md](sealed-channel.md): how controller messages are encrypted and authenticated.
- [typed-code.md](typed-code.md): joining with a short typed code instead of the link (a password-authenticated key exchange).

## The phone page

- [controller-page.md](controller-page.md): the controller page: its parts, screens and checks.
- [page-addons.md](page-addons.md): comfort settings, alerts, the glossary and the table extras on the phone.
- [camp-screens.md](camp-screens.md): before a run: choosing heroes and the Altar of Hope.
- [inn-screens.md](inn-screens.md): shops and the Inn: the shopping cart, the trainer, selling, Drop from bag, loot.

## The Shared Screen

- [host-panel.md](host-panel.md): the host's F8 panel and the fight banner: files, look, behaviour.
- [host-panel-flow.md](host-panel-flow.md): the panel's two tabs and its step-by-step guides.
- [qr.md](qr.md): how the QR codes are made.

## Playing Online

- [remote-library.md](remote-library.md): the remote play library: Auto Relay and the two direct ways.
- [screen-share.md](screen-share.md): the built-in screen share: how it works, its limits and its log lines.

The relay itself is described in `relay/README.md` and `relay-go/README.md`.
