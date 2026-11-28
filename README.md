Plugin for ffxiv that scales character models based on their health. Based on Shrinkage by mikelosx - https://github.com/mikelosx/Shrinkage

There are slash commands now!
/scale <num> [num]

This will change your scale to the provided number or a random number between the two provided numbers (if you use two numbers).
For example:
/scale 2
sets you to scale 2

/scale 1 70
sets you to a random scale between 1 and 70

/grow <num> [num]
increases your scale by num percent or a random value if you provide two numbers.
/grow 1 100
increases your scale by between 1 and 100 percent

/shrink works the same way only in reverse.

## Sync

The Sync checkbox publishes your scale to `sc.rpg.town` and applies scales from other players who are also syncing. The plugin sends a hash of your character id and your current scale. It does not send your raw character id.

The first time sync connects, the server issues a secret and the plugin stores it in `sync_secret.txt` inside the plugin config folder. Copy that file to another PC to use the same account there. The config window can also copy, import, or rotate the secret. Rotating signs out every other PC.

If the character is already registered to someone else, the window shows a one-time code. Paste it into that character's Lodestone bio and click Verify. The server looks the character up itself. After a successful verify, further moves of that character require a new code on the same Lodestone profile.
