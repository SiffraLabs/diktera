<img src="docs/bilder/diktera.svg" width="96" alt="Diktera">

# Diktera

**Gratis, blixtsnabb och 100 % lokal diktering på svenska för Windows.**  
*Ett open source-alternativ till Wispr Flow och Superwhisper — byggt av [SiffraLabs](https://siffralabs.se).*

*Diktera hette DiktoFlow fram till version 0.1.0.*

[![License: MIT](https://img.shields.io/badge/License-MIT-green.svg)](LICENSE)
[![Platform: Windows](https://img.shields.io/badge/Platform-Windows%2010%2F11-blue.svg)](#installation-windows)
[![Offline: 100%](https://img.shields.io/badge/Moln-%200%25%20(100%25%20lokalt)-brightgreen.svg)](#varför-diktera)

---

## Vad är Diktera?

**Diktera** är ett litet Windows-verktyg som ligger tyst nere vid klockan (System Tray). Håll in en valfri push-to-talk-knapp (musens sidoknapp, `Höger Ctrl` eller `F9`), prata svenska och se texten skrivas in live precis där markören står — i mejl, Slack, Teams, Word, webbläsaren eller terminalen.

All tal-till-text körs **helt lokalt på din egen dator** med **Klang Pianissimo-sv** (`int8` på CPU, **0 MB VRAM**, ~180 ms/steg). Inget ljud lämnar någonsin din dator.

### Varför Diktera?
- **Byggt för svenska:** Drivs av [KlangAI/pianissimo-sv-onnx](https://huggingface.co/KlangAI/pianissimo-sv-onnx) (samt valfri `KB-Whisper` på GPU) — betydligt bättre svenska än standard-Whisper och Windows inbyggda diktering.
- **100 % offline & GDPR-säkert:** Ingen prenumeration, inget konto, ingen ljuddata skickas till molnet.
- **0 GB grafikkort krävs:** Körs lätt och tyst på en vanlig laptop-CPU (0 MB VRAM).
- **Live-streaming:** Texten dyker upp medan du pratar (LocalAgreement-2), inte först när du släpper knappen.
- **Egen ordlista (hot-reload):** Lägg till egna facktermer, företagsnamn och engelska låneord i `replacements.json` — slår igenom direkt utan omstart.

---

## Jämförelse: Diktera vs alternativ

| Funktion | **Diktera** | Wispr Flow | Windows Röstinmatning (`Win+H`) | Superwhisper |
|---|---|---|---|---|
| **Pris** | **Gratis (MIT Open Source)** | ~130–160 kr/mån | Gratis | Gratis / Pro ~90 kr/mån |
| **Svensk precision** | **Mycket hög (Pianissimo-sv)** | Hög | Medel | Medel–Hög |
| **100 % lokalt / GDPR** | **Ja (0 moln)** | Nej (moln) | Nej (moln) | Delvis (lokala modeller) |
| **Kräver GPU / VRAM** | **Nej (CPU, 0 MB VRAM)** | Nej (moln) | Nej (moln) | Ofta tung på CPU |
| **Plattform** | **Windows 10/11** | macOS / Windows | Windows | macOS / iOS |
| **Egen ordlista (JSON)** | **Ja (hot-reload)** | Ja | Nej | Ja |

---

## Installation (Windows)

### Alternativ 1: Färdig installer (rekommenderas — ingen Python eller WSL krävs)
1. Ladda ner senaste **`Diktera-Setup-x.y.z.exe`** under **[Releases](https://github.com/SiffraLabs/diktera/releases)**.
2. Kör installationsfilen (kräver inga administratörsrättigheter).
   > **Obs om Windows SmartScreen:** Eftersom Diktera är ett gratis open source-projekt utan dyrt Microsoft-certifikat kan Windows visa *"Windows skyddade din dator"*. Klicka på **Mer info → Kör ändå**.
3. Första gången Diktera startar laddar den ner den svenska språkmodellen (cirka 630 MB) till `%LOCALAPPDATA%\Diktera\models`. Har du haft DiktoFlow flyttas modellen, inställningarna och ordlistan över, och DiktoFlow ersätts.

### Användning

<p>
<img src="docs/bilder/cellen.png" width="340" alt="Diktera öppnad från ikonen vid klockan: läget Redo, knappen F9, mikrofonen och dagens antal ord">
<img src="docs/bilder/baren.png" width="300" alt="Baren medan man pratar: ljudvågen, tiden och knappen F9">
</p>

Diktera är ikonen **Dk** vid klockan. Klicka på den för att öppna fönstret (till vänster ovan); klicka utanför så stängs det. Första gången Diktera startar visar den ett välkomstfönster i tre steg: välj knappen, prova mikrofonen och vänta in den svenska modellen.

Medan du håller in knappen och pratar syns en liten bar ovanför Aktivitetsfältet (till höger ovan). Den visar:
- **Ljudvågen och tiden** medan du pratar, och **Skriver** när du släppt knappen.
- **Hur många ord** som skrevs och i vilken app, och sedan glider den ner.
- **Hämtar svenska modellen** med hur långt hämtningen kommit, om du trycker innan modellen är klar.
- **Ingen mikrofon** eller **Motorn svarar inte**, med en knapp som rättar det.
- **Texten ligger i Urklipp** när appen du skriver i inte tar emot text (till exempel ett program som körs som administratör). Klistra in med Ctrl+V.

Vill du bara ha ikonen: **Inställningar → Allmänt → Bara ikonen**.

<p><img src="docs/bilder/installningar.png" width="560" alt="Inställningarna: sidan Knappen med fyra knappar att välja mellan"></p>

Klicka på **Inställningar** i fönstret för att:
- **Byta knapp:** musens framåt- eller bakåtknapp, `Höger Ctrl` eller `F9` (bra på en bärbar dator). Du kan också trycka på knappen du vill ha, så väljs den.
- **Välja mikrofon:** alla mikrofoner i Windows, med en mätare som visar att den hör dig.
- **Ändra ordlistan:** skriv det du säger och det som ska skrivas, till exempel `Siffra Labs` → `SiffraLabs`, och tryck Enter. Ändringen gäller direkt.
- **Starta med Windows.**

När det finns en ny version av Diktera på GitHub säger en liten ruta vid klockan det. Ordlistan och inställningarna följer med när du uppdaterar.

---

### Alternativ 2: Kör från källkod (för utvecklare)

Kräver Python 3.11–3.13 (och .NET 10 SDK, versionen i global.json, om du även vill bygga Windows tray-klienten):

```bash
git clone https://github.com/SiffraLabs/diktera.git
cd diktera
pip install -e .

# Starta den lokala WebSocket-servern (Pianissimo-sv på CPU)
diktera-server
```

Vill du köra **KB-Whisper medium på NVIDIA GPU** istället (t.ex. om du blandar mycket engelska fraser):

```bash
pip install -e ".[gpu]"
diktera-server --backend whisper --device cuda
```

Bygga Windows tray-klienten lokalt:
```powershell
dotnet build windows/DikteraTray/DikteraTray.csproj -c Release
```

---

## Vanliga frågor (FAQ)

**Skickas något ljud till internet?**  
Nej. Efter att språkmodellen laddats ner en gång från Hugging Face körs all transkribering 100 % lokalt på `127.0.0.1` (din egen dator). Du kan dra ur nätverkskabeln och diktera helt offline.

**Fungerar Diktera på en vanlig laptop utan grafikkort?**  
Ja! Standardmodellen (`KlangAI/pianissimo-sv-onnx` i `int8`) körs på CPU med 4 trådar och använder 0 MB VRAM.

**Hur lägger jag till egna ord eller företagsnamn?**  
Klicka på ikonen vid klockan → **Ordlista**, skriv det felhörda ordet och den rätta stavningen och tryck Enter. Det gäller direkt på nästa diktering.

**Varför funkar inte musens sidoknapp på min laptop?**  
Om du saknar sidoknappar på musen: klicka på ikonen → **Inställningar** → **Knappen** och välj **Höger Ctrl** eller **F9**.

---

## English Summary

**Diktera** (formerly DiktoFlow) is a free, MIT-licensed, 100% offline Swedish live dictation tool for Windows — built as a local open-source alternative to Wispr Flow. Powered by **KlangAI Pianissimo-sv** (`onnx-asr`, CPU `int8`, 0 MB VRAM, ~180 ms/step) with a lightweight native Windows System Tray client with a small window and a recording bar, global push-to-talk (mouse side buttons or keyboard), live microphone switching, and a hot-reloading custom dictionary.

Built and maintained by **[SiffraLabs](https://siffralabs.se)**.

The bundled Be Vietnam Pro font is licensed under the SIL Open Font License 1.1 (`windows/DikteraTray/Resurser/OFL.txt`).
