# AppAvvio – note per lo sviluppo

## Rilasci e aggiornamento automatico (da rispettare a ogni pubblicazione)

Le app non usano mai l'API REST di GitHub (`api.github.com`) per gli aggiornamenti: senza token permette 60 richieste l'ora per indirizzo IP, in comune fra tutti i dispositivi della stessa rete. Leggono solo link di github.com senza quel limite, e quei link si costruiscono dal **tag** e dai **nomi fissi dei file**: se una release non rispetta le regole qui sotto, le copie installate non la vedono o non riescono a scaricarla. Non reintrodurre l'API (né `GithubSource` di Velopack) per comodità.

Come controlla (`UpdateService`):
- Aggiornamento: Velopack con `SimpleWebSource` su `https://github.com/LoLler111/AppAvvio/releases/latest/download/`,
  cioè i file dell'ultima release.
- Novità (pagina Aggiornamenti): il feed pubblico `https://github.com/LoLler111/AppAvvio/releases.atom` (ultime 10
  release), con le note della release convertite da HTML in testo.

Regole per ogni release (`.github/workflows/release.yml` + `scripts/release.ps1`):
1. Tag `vX.Y.Z` uguale alla versione dell'app.
2. **Mai pre-release** e mai lasciata in bozza: `releases/latest` considera solo l'ultima release pubblicata non
   pre-release. (Il feed non distingue le pre-release: finirebbero anche nelle novità.)
3. Nella release devono esserci, con questi nomi esatti: `releases.win.json` e `AppAvvio-X.Y.Z-full.nupkg`
   (più Setup e Portable per chi installa a mano). Non rinominarli né toglierli.
4. Le note della release (`--notes-file release-notes.md`) sono il testo mostrato nelle novità: scriverle per l'utente.
5. I pacchetti escono **senza delta** (`vpk pack --delta None`). Se un giorno si attivano i delta, l'ultima release
   conterrebbe solo il delta dalla versione precedente e Velopack lo applicherebbe anche a chi ha saltato versioni:
   prima va aggiunto il controllo che c'è in Altrove/SoundBoardKing (`UpdateService.WithSafeDeltasAsync` +
   `ReleaseFeed`), che usa il delta solo se la versione installata è quella precedente.
6. Se cambia il repository va aggiornato `UpdateService.Repository`.

Prova: `tests` con `--github` controlla il feed vero da un client di versione precedente.
