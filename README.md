# <img src="docs/bilder/ikon.png" width="40" align="top" alt=""> Diktera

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
<img src="docs/bilder/baren.png" width="250" alt="Baren medan man pratar: Spelar in, släpp F9 när du är klar, med ljudnivån och tiden">
</p>

Diktera är ikonen **Dk** vid klockan. Klicka på den för att öppna fönstret (till vänster ovan); klicka utanför så stängs det. Medan du håller in knappen och pratar syns en liten bar ovanför Aktivitetsfältet (till höger ovan). Vill du bara ha ikonen: högerklicka och slå av **Visa baren medan du pratar**.

Ikonen visar läget:
- **Korallröd:** Redo. Håll in knappen och prata.
- **Mörkblå:** Spelar in och skriver texten där markören står.
- **Grå:** Laddar språkmodellen eller startar.

Klicka på **Inställningar** i fönstret, eller högerklicka på ikonen, för att:
- **Byta push-to-talk-knapp:** `Mouse5` (framåt), `Mouse4` (bakåt), `Höger Ctrl` eller `F9` (perfekt för laptop).
- **Välja mikrofon:** Lista över alla anslutna mikrofoner i Windows.
- **Öppna ordlista (`replacements.json`):** Lägg till egna ersättningar (t.ex. `"Siffra Labs": "SiffraLabs"`). Finns också som **Ordlista** i fönstret.
- **Starta med Windows:** Enkel kryssruta.

---

### Alternativ 2: Kör från källkod (för utvecklare)

Kräver Python 3.11–3.13 (och .NET 8 SDK om du även vill bygga Windows tray-klienten):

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
Klicka på ikonen vid klockan → **Ordlista** och lägg till par som `"felhört ord": "Rätt stavning"`. Spara filen — det slår igenom direkt på nästa diktering.

**Varför funkar inte musens sidoknapp på min laptop?**  
Om du saknar sidoknappar på musen: högerklicka på ikonen → **Push-to-talk-knapp** → välj **Höger Ctrl** eller **F9**.

---

## English Summary

**Diktera** (formerly DiktoFlow) is a free, MIT-licensed, 100% offline Swedish live dictation tool for Windows — built as a local open-source alternative to Wispr Flow. Powered by **KlangAI Pianissimo-sv** (`onnx-asr`, CPU `int8`, 0 MB VRAM, ~180 ms/step) with a lightweight native Windows System Tray client with a small window and a recording bar, global push-to-talk (mouse side buttons or keyboard), live microphone switching, and a hot-reloading custom dictionary.

Built and maintained by **[SiffraLabs](https://siffralabs.se)**.

The bundled Be Vietnam Pro font is licensed under the SIL Open Font License 1.1 (`windows/DikteraTray/Resurser/OFL.txt`).
