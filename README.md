# AppAvvio

App desktop per Windows in C# / .NET 10 / WPF.

## Uso quotidiano

1. Premi **Aggiungi app** e scegli i collegamenti del menu Start, cercandoli per nome. Puoi anche usare **Scegli un file** per aggiungere eseguibili e collegamenti.
2. Riordina le app trascinandole o usando le frecce.
3. Premi **Modifica** per scegliere un’attesa: subito, 10 secondi, 30 secondi, un minuto o un valore personalizzato. L’attesa parte dopo il precedente avvio; per la prima app parte all’inizio della sequenza. Non attende il caricamento completo del programma precedente.
4. Attiva **All’accesso a Windows**. Da **Opzioni** puoi scegliere se mostrare la finestra all’accesso.
5. Usa **Avvia adesso** per provare. **Interrompi** ferma le attese e gli avvii successivi; le app già aperte rimangono aperte.

All’accesso AppAvvio parte tramite un’attività di Utilità di pianificazione dell’utente, quindi subito e non dopo il ritardo con cui Windows apre le altre app di avvio. Le app vengono aperte prima della verifica degli avvii di Windows, che segue a fine sequenza (o dopo un minuto). Se l’attività non può essere creata, AppAvvio usa la voce di registro Run come in precedenza. Le registrazioni esistenti vengono convertite al primo avvio della nuova versione.

Alcune app, come Discord, si riaggiungono all’avvio di Windows quando è attiva la loro opzione di apertura automatica: in quel caso Windows le apre da solo, tardi e fuori dalla sequenza. AppAvvio le ridisattiva a ogni accesso (vedi sotto); per evitarlo del tutto, disattiva l’opzione nell’app (Discord: Impostazioni → Impostazioni di Windows → Apri Discord). Per un’app da avere subito, mettila in cima alla sequenza con attesa **Subito**.

La pagina **Sequenza** mostra in alto quante app partono con Windows, quante sono nella sequenza, quante sono state disattivate e le correzioni degli ultimi 7 giorni; sotto, la linea temporale dell’ultima sequenza indica quando è stata aperta ogni app e la colonna **Esito** il risultato.

Se un’app apre sempre la sua finestra e non ha un’opzione per partire nell’area di notifica (per esempio il nuovo Epic Games Launcher), in **Modifica** scegli cosa fare della finestra dopo l’avvio: **Chiudila** equivale a premere la X, adatta alle app che restano vicino all’orologio; **Riducila a icona** la lascia nella barra delle applicazioni. AppAvvio aspetta la finestra per al massimo un minuto, agisce una sola volta su ogni finestra comparsa dopo l’avvio e non termina mai i programmi; l’esito è nel **Monitor regole**. Non è disponibile per le app Store e non agisce su app già in esecuzione o aperte come amministratore.

Le modifiche vengono salvate automaticamente. L’interruttore di una riga mette in pausa quell’app. Percorso, opzioni di avvio e cartella di lavoro si trovano in **Modifica → Dettagli avanzati**.

## Avvio di Windows

La pagina **Avvio di Windows** elenca le app che si aprono con Windows (registro, cartelle di avvio, Utilità di pianificazione e app del Microsoft Store) e, per ognuna, la scelta in vigore: **Nella sequenza**, **Disattivata da AppAvvio** o **Lasciata a Windows**. Ogni riga ha i pulsanti **Sequenza · Off · Windows** per cambiare scelta con un clic; i filtri (Tutte, Sequenza, Disattivate, Windows, Nuove) mostrano quante app ricadono in ogni regola. Le app comparse dopo l’ultimo controllo sono indicate come **Nuova**, compaiono in un riquadro con le tre scelte e producono un avviso, ma non vengono modificate. Ricerca e opzione per mostrare le voci di sistema permettono di consultare anche gli altri avvii. Le voci di sistema (per tutti gli utenti, policy, servizi) restano in sola lettura.

**Sposta nella sequenza** conserva l’avvio originale, disattiva la voce Windows e attiva AppAvvio all’accesso. Una conferma spiega l’effetto prima della modifica. Per queste app, **Torna all’avvio di Windows** ripristina la voce originale e rimuove la riga dalla sequenza. Per le app aggiunte manualmente, **Togli dalla sequenza** non disinstalla il programma.

**Disattiva avvio** e **Riattiva avvio** agiscono sull’avvio Windows senza aggiungere l’app alla sequenza. I dati di ripristino sono conservati anche dopo la chiusura. Le app Store vengono disattivate come in Gestione attività, con uno stato che l’app non può riattivare da sola; nella sequenza si aprono tramite `shell:AppsFolder`.

### Le tue scelte restano valide

Con l’opzione **A ogni accesso, ridisattiva le app che hanno riattivato da sole il proprio avvio** (attiva in modo predefinito, nella pagina **Avvio di Windows**), AppAvvio ricontrolla le app che hai disattivato o messo nella sequenza:

- all’accesso, prima di aprire le app: legge solo le voci già note, quindi è rapido e spesso precede l’apertura da parte di Windows;
- circa un minuto dopo, quando app come Discord hanno avuto il tempo di riaggiungersi;
- alla chiusura di AppAvvio e alla disconnessione da Windows.

Se un’app ha riattivato il proprio avvio, la voce viene disattivata di nuovo. Se il comando è cambiato (di solito dopo un aggiornamento), il nuovo comando diventa la copia di ripristino e la sequenza segue il nuovo percorso. Le ultime correzioni sono elencate nella pagina e, insieme a sequenze, nuove app e scelte fatte da te, nella pagina **Monitor regole**; la prima correzione di ogni app produce anche una notifica. Per annullare, premi **Windows** sulla riga dell’app, oppure **Torna all’avvio di Windows** nella sequenza.

La ricerca viene eseguita in background. Gli avvisi rimangono separati dallo stato di esecuzione e non vengono sovrascritti dalla scansione. I controlli segnalano file mancanti, avvii originali riattivati o modificati e possibili duplicati. Le sole correzioni automatiche sono quelle descritte sopra, per le app di cui hai già scelto cosa fare. Una scansione incompleta viene segnalata.

## Avvio discreto

Con l’opzione per non mostrare la finestra, all’accesso AppAvvio resta nell’area di notifica. Il menu dell’icona permette di aprire la finestra, interrompere la sequenza o uscire. Riaprendo AppAvvio dal menu Start viene mostrata l’istanza già attiva. Gli errori di avvio delle app producono una notifica quando la finestra è nascosta. Chiudere la finestra termina AppAvvio e interrompe le attese ancora in corso.

## Dati e limiti

Impostazioni e copia precedente si trovano in `%LOCALAPPDATA%\AppAvvio\Data`. Il salvataggio valida i dati prima di sostituire il file. Se il caricamento fallisce, l’app conserva i dati e blocca le modifiche.

La scansione include registro Run/RunOnce/policy nelle viste 32/64 bit, cartelle di avvio e attività pianificate per accensione/accesso. Le attività utente compatibili conservano l’XML originale e possono essere ripristinate se la definizione non è cambiata. Attività di Windows, elevate, al boot o con condizioni particolari restano consultabili con gestione manuale.

I servizi non sono elencati. Le app Store sono lette dai manifest dei pacchetti installati per l’utente. Il selettore cerca i collegamenti del menu Start, non costituisce un inventario completo di tutte le app installate. Per altre app si può scegliere un collegamento. Il controllo dei processi già attivi funziona per eseguibili con percorso identico, non per collegamenti, launcher e app Store. La presenza di un collegamento non garantisce che la sua destinazione sia ancora valida.

## Installazione e aggiornamenti

Scaricare `AppAvvio-win-Setup.exe` dalle [release](https://github.com/LoLler111/AppAvvio/releases/latest). Nell’app usare **Aggiornamenti → Controlla aggiornamenti → Scarica e installa**. Dopo download e verifica del pacchetto l’app si riavvia. Impostazioni e backup restano separati dai binari. Le build di sviluppo leggono le novità ma non si aggiornano automaticamente.

I pacchetti non hanno una firma Authenticode; Velopack gestisce la verifica di integrità.

## Sviluppo e verifica

- Avvio: `dotnet run --project AppAvvio.csproj`.
- Test: `dotnet run --project tests/AppAvvio.Tests.csproj -c Release`.
- Test e anteprime WPF: aggiungere `-- --render`. Le immagini sono in `artifacts/screenshots`; le anteprime usano dati di prova senza salvare impostazioni personali.
- Integrazione Task Scheduler: aggiungere `-- --scheduler-integration`. Crea e rimuove un’attività temporanea, senza eseguirne il comando.
- Pacchetto locale: `./scripts/release.ps1 -Version 0.7.5`.
- Pubblicazione: aggiornare versione e note, quindi pubblicare il tag `vX.Y.Z`. Il workflow crea installer e feed. Conservare feed e pacchetti nupkg nelle release.

Verifiche manuali per una versione installata: aggiunta e riapertura, salvataggio in caso di errore del disco, avvio al login con e senza finestra, riapertura dall’icona e dal menu Start, interruzione durante l’attesa, aggiornamento e riavvio, ridimensionamento e navigazione da tastiera.
