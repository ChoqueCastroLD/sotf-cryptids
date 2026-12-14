# Changelog

## 1.1.9
- Multiplayer: a player joining asks the host again (a few times) until everything has arrived, instead of missing it when the first answer gets lost.
- Multiplayer: loot and the trophy head for a guest are sent again until they arrive, and never given twice.
- Multiplayer: a guest who missed the moment still sees the lair tree fall and gets the trophy.
- Multiplayer: breaking free and going down are sent more than once, so a lost message can't leave you stuck in a grab.
- Multiplayer: fixed the "exception thrown while handling lost packet" errors that could fill the log during heavy network traffic.
- The host and every player need this version (the network messages changed).

## 1.1.8
- Dedicated servers: the mod now loads on a dedicated server, which runs the Slender Man and the Bigfoot for everyone (their AI, damage, loot, felled trees and the save) while each player sees, hears and feels them on their own machine. Install it on the server and on every player.

## 1.1.7
- Faster to get into a game: the cryptids' sounds are now made in the background while you are on the title screen, instead of while the world loads. They sound exactly the same.

## 1.1.6
- Smoother performance during the Bigfoot fight.
- More robust: an error in the cryptid damage or tree-strike checks can no longer break the game's own hits and weapon swings.
