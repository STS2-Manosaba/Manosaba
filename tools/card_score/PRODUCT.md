# Product

<!-- impeccable:product-schema 1 -->

## Platform

web

## Stack

One self-contained static HTML file. `build_v2.py` (Python standard library) fills `report_template_v2.html` with committed JSON; plain CSS and JavaScript, no framework, no bundler. Published on Cloudflare Pages from the branch `web` (see README.md).

## Users

- The mod's developers. They look for characters and cards that are too strong or too weak before changing them.
- Players of the mod (a character mod for Slay the Spire 2 based on 魔法少女ノ魔女裁判, "Manosaba"). They want to know which characters win and which cards are worth taking. (Inferred: the owner plans a public site.)

## Product Purpose

Answer two questions, in this order: which characters are strong and which are weak (win rate), and, for one character, which cards are strong and which are weak. The previous page showed three different scores, three averaging methods and several switches; the owner found it confusing. Success: each question is answered at a glance, with one number per thing.

## Positioning

Every number comes from the real game engine played by a bot over tens of thousands of complete runs, including random card choices that measure what a card is worth, not from opinion or player votes.

## Operating Context

- Opened from a chat link on a phone, or on a desktop next to the game or the code.
- Data changes when cards or the bot change, not daily.

## Capabilities and Constraints

- 13 characters. Per character: clear rate with its error range, share of runs that pass act 1, number of runs, date.
- Per card (about 40 to 70 own cards per character, plus shared cards): strength (1.00 = the middle of the same character and rarity) with a 95% range; points gained by taking the card over skipping it, in total and for acts 1, 2 and 3; rarity, type, cost, effect text, upgraded effect and upgraded strength.
- Views: character ranking; one character with its strongest and weakest cards and the full list (search, rarity filter, shared cards on request, sortable); how the numbers are made.
- Single player only for now. Multiplayer results are added later (owner's decision), so the ranking must have room for a second set of numbers.
- Strength must not be compared between characters. Win rates are those of the bot, not of people.
- The page must work as a single file without a server.

## Brand Commitments

None binding. The mod's name is Manosaba. UI language is Traditional Chinese; card and character names as in the game's zht localization.

## Evidence on Hand

Real data only: `output/sim.json`, `output/pick_stats.json`, `output/midscan.json`, `output/data.json`. Character art exists in the mod (`Manosaba/Manosaba/images/characters/<id>/`), but using it on a public page has not been decided. No testimonials or player statistics exist.

## Product Principles

1. Win rates first, then the cards of one character.
2. One number per thing. Details appear only when asked for.
3. Say how sure a number is; never present a difference inside the error as a ranking fact.
4. Works on a phone.

## Accessibility & Inclusion

Strong and weak must not be told apart by colour alone.
