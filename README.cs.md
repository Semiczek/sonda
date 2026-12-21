# Sonda 2.0 pro Windows

**Česky** · [English](README.md) · [Stáhnout pro Windows](https://github.com/Semiczek/sonda/releases/download/v2.0.0-beta.1/Sonda-2.0.0-beta.1-windows.zip) · [JSPD Tech](https://jspdtech.cz/)

Zjisti, jak rychle se vybíjí baterie, které aplikace nejvíc zatěžují procesor a proč Windows přestávají vidět zařízení USB. Sonda spojuje přehled výkonu, záznam připojení a odpojení i volitelný režim pro práci na baterii.

![Přehled spotřeby notebooku se simulovanými hodnotami](docs/laptop-cs.png)

*Ukázky používají simulovaná zařízení a hodnoty.*

Stáhni ZIP z [prvního vydání](https://github.com/Semiczek/sonda/releases/tag/v2.0.0-beta.1) a rozbal ho. Na českých Windows se zobrazí čeština, jinde angličtina. Jazyk lze vynutit parametrem `--cs` nebo `--en`. Formát čísel a data vychází z místního nastavení systému.

Dvojklikem otevři **Sonda-2.0.exe**. Stačí samotný soubor na Windows 10 nebo 11 s .NET Frameworkem 4.8. Aplikace běží lokálně. Nemá instalátor, nepřidává službu ani ovladač a nepotřebuje připojení k internetu. Vlastní sestavení není digitálně podepsané. Při běžném otevření zůstávají nastavení notebooku beze změny.

Stažený ZIP můžeš před rozbalením ověřit příkazem `Get-FileHash .\Sonda-2.0.0-beta.1-windows.zip -Algorithm SHA256`. Výsledek porovnej se souborem [SHA256SUMS.txt](https://github.com/Semiczek/sonda/releases/download/v2.0.0-beta.1/SHA256SUMS.txt).

## Práce na baterii

1. Na kartě **Notebook** si vyber, jestli chceš snížit jas interního panelu nejvýš na 35 % a přepnout na 60 Hz. Nižší jas se nezvýší. Frekvence se mění pouze u jediného podporovaného panelu se stejným rozlišením. Při změně může obraz krátce zhasnout.
2. Na nabíječce zvol **Připravit na baterii** a nech Sondu otevřenou. Režim se použije po příštím odpojení adaptéru. Pokud už notebook běží na baterii, použij **Zapnout úsporu**. Po spuštění zkontroluj stav **Aktivní**.
3. Sondu můžeš minimalizovat. Při ručním vypnutí, připojení adaptéru nebo zavření Sondy se obnoví původní plán. Další spuštění úspory opět vyžaduje tvou volbu. Pokud plán mezitím změníš ve Windows, Sonda tvoji novou volbu zachová.

Režim vytváří [dočasnou kopii napájecího plánu](https://learn.microsoft.com/en-us/windows/win32/api/powrprof/nf-powrprof-powerduplicatescheme). V kopii upravuje pouze hodnoty pro běh z baterie. Maximální stav procesoru sníží nejvýš na 70 %, minimální nejvýš na 5 % a vypne boost. U podporovaných tříd CPU nastaví [preferenci úspory](https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/options-for-perf-state-engine-perfenergypreference) nejméně na 90 ze 100. Nastaví [práh spořiče Windows](https://learn.microsoft.com/en-us/windows-hardware/customize/power-settings/battery-threshold) na 100 % a vypnutí displeje nejdéle po dvou minutách nečinnosti. Dobu uspání nemění. Skutečné chování záleží na ovladači, aktivních zásadách Windows a firmwaru. Stav 70 % neznamená úsporu 70 % ani pevné omezení ve wattech.

Náročné úlohy mohou běžet pomaleji. Před hrou nebo velkým sestavením můžeš použít **Vrátit původní plán**. Režim nevypíná grafický adaptér, Wi-Fi ani aplikace a nemění BIOS. Po pádu nebo nuceném ukončení může zůstat aktivní kopie. Spusť stejnou verzi Sondy znovu pod stejným účtem. Při startu se pokusí obnovit původní plán pomocí záznamu chráněného Windows v %LOCALAPPDATA%\Sonda\ultra-v2.bin. V případě potíží lze původní plán vybrat ručně v Ovládacích panelech v Možnostech napájení. Živý přechod do úspory a zpět se na uživatelském notebooku netestoval.

## Jak číst údaje na kartě Notebook

- **Baterie** ukazuje výkon při vybíjení nebo nabíjení. Po alespoň 15 použitelných vzorcích při vybíjení se zbývající energie vydělí průměrným příkonem až za poslední minutu. Výdrž se změní se zátěží. Při běhu ze sítě neukazuje spotřebu ze zásuvky.
- **Procesor** používá počítadla Windows pro [Intel RAPL](https://www.intel.com/content/www/us/en/developer/articles/technical/software-security-guidance/advisory-guidance/running-average-power-limit-energy-reporting.html). Jádra PP0 jsou už součástí celkového údaje PKG, proto se obě hodnoty nesčítají.
- **NVIDIA** se měří jen po výběru **Měřit** přes knihovnu NVML dostupnou v systémovém adresáři. Dotazování může udržovat grafiku aktivní. Při přípravě a spuštění úspory se měření vypíná. Pro diagnostiku ho můžeš znovu zapnout.
- **Vytížení CPU** ukazuje podíl na procesorovém čase za interval, souhrnně podle názvu procesu. Samostatné watty aplikace z těchto procent určit nelze. RAM je v GiB, disk v MB/s, panel ukazuje jas a obnovovací frekvenci.
- **Export CSV** uloží nejvýše posledních 24 hodin měření aktuální relace. Neobsahuje názvy aplikací. Neznámé údaje jsou prázdné. Energie pod grafem se počítá z dostupných vzorků v dané relaci a delší výpadky se nepřičítají.

Pro srovnání nech na baterii několik minut běžet stejnou práci nejprve v původním plánu a pak s Ultra úsporou. Srovnej odběr z baterie při srovnatelné zátěži. Samotné watty CPU nemusí vystihnout rozdíl ve výdrži.

## Napájení

Vlevo otevři **Napájení** a vyber port. Z přehledu **Porty USB** se sem dostaneš také tlačítkem **Zkontrolovat napájení**. Ve výchozím nastavení se předvolí port 2, pokud je dostupný. Číslo je místní pro daný rozbočovač.

**Ověřit port** odešle ovladači rozbočovače standardní dotaz na identifikaci USB. Pokud port nehlásí zařízení, Windows mohou dotaz zastavit už na straně počítače. Kód 433 znamená, že ovladač pro daný dotaz žádné zařízení nenalezl. Přes kabel přitom může jít napájení. Sonda neodesílá vlastní příkazy výrobce, neprovádí reset a nemění napětí.

U rozpoznaného zařízení se Sonda pokusí načíst deklarovaný maximální proud aktivní USB konfigurace z pole [bMaxPower](https://learn.microsoft.com/en-us/uwp/api/windows.devices.usb.usbconfigurationdescriptor.maxpowermilliamps). Hodnotu ve wattech dopočítá pro předpokládaných 5 V. Tento údaj neříká, kolik zařízení právě odebírá ani jakou dohodu o napájení USB Power Delivery má. Pro skutečný odběr v kabelu použij vhodný průchozí USB měřič s měřením V, A, W a Wh.

**Baterie notebooku** ukazuje [výkon hlášený Windows](https://learn.microsoft.com/en-us/windows/win32/api/winnt/ns-winnt-system_battery_state) a průběh jeho velikosti za poslední dvě minuty. Zelená ukazuje vybíjení, modrá nabíjení. Energie v obou směrech se počítá samostatně z dostupných vzorků od spuštění. Úseky bez údajů a mezery nad 3,5 sekundy se vynechávají. Při napájení z adaptéru nelze z baterie zjistit příkon ze zásuvky. Export na této kartě uloží posledních maximálně 24 hodin vzorků baterie v této relaci do CSV.

### Orientační porovnání i pro zařízení bez datového spojení

1. Přepni notebook na provoz z baterie. Nech stejný jas obrazovky, stejnou zátěž a stejné ostatní přístroje. Odpoj zkoumané zařízení.
2. Jakmile Windows hlásí vybíjecí výkon, stiskni **Spustit porovnání**. Počkej 30 sekund.
3. Na výzvu připoj zkoumané zařízení a potvrď druhý krok. Po dalších 30 sekundách je odpoj a potvrď třetí měření.
4. Výsledek odhaduje změnu výkonu celého notebooku ve wattech. Obsahuje i ztráty měničů, změny činnosti počítače a možnou chybu snímače. Při napájení z adaptéru nebo bez použitelného údaje nelze test dokončit.

Z každého kroku se po pěti sekundách na ustálení použije medián výkonu. Od prostředního kroku se odečte průměr obou měření bez zařízení. Aplikace vypíše odhad nárůstu jen tehdy, když překročí 0,35 W, rozdíl mezi krajními měřeními i dvojnásobek nejvyšší mediánové absolutní odchylky. Jde o orientační pravidlo pro potlačení kolísání, přesnost konkrétního senzoru tím není zaručena.

## Test připojení

![Průzkumník USB se simulovanou čtečkou karet](docs/devices-cs.png)

1. Nech cílové USB zařízení odpojené. Po spuštění počkej, až se vlevo dole objeví **Sledování běží**.
2. Stiskni **Spustit test**. Do 30 sekund připoj zařízení datovým kabelem. Pro srovnání s telefonem použij pro každé zařízení samostatný test a stejný port.
3. Podívej se do **Záznamu**. Nejnovější události jsou nahoře. Záznam pokračuje i po skončení měření, dokud aplikaci nezavřeš. Výsledek dole počítá pouze změny USB během právě provedeného testu. Předchozí řádky v seznamu zůstávají.
4. Výběrem řádku otevřeš podrobnosti. Stejné VID a PID se mohou objevit vícekrát, protože každá funkce složeného zařízení může mít samostatnou položku. Pro bližší určení hledej čas, umístění a úplné ID instance.

## Jak číst výsledky

- **Všechna zařízení** zahrnují přítomné položky Plug and Play, včetně interních a virtuálních. Jedna fyzická věc může představovat několik položek.
- **USB** ukazuje položky přímo na sběrnici USB. Další rozhraní mohou mít třídu HID, Bluetooth nebo sériový port. Seznam Bluetooth pochází z Windows. Aplikace nevyhledává v okolí.
- **Porty USB** zobrazuje stav jednotlivých logických portů hlášený ovladačem rozbočovače. Zahrnuje interní připojení a logické větve, takže součet neodpovídá počtu konektorů. Bez datového spojení může zařízení stále odebírat proud. Při omezení přístupu k rozbočovači funguje sledování Plug and Play samostatně.
- **Potíže** zachytí problémy hlášené systémem a krátké výskyty, u kterých nebylo možné získat podrobnosti. U chyby identifikace mohou být ID generovaná systémem.
- **Záznam** uchovává posledních 3 000 změn aktuální relace v paměti. Krátký signál nemusí být zachycen, pokud se neobjeví ve Windows ani při kontrole portu.
- **Dřívější USB** ukazuje aktuálně nepřítomné položky, které Windows stále evidují, a dostupné poslední časy připojení a odpojení. Nejde o kompletní historii všech událostí.

**Ctrl+F** vyhledává v otevřené sekci, **Esc** smaže filtr a **F5** obnoví údaje. **Export CSV** uloží právě viditelné položky, včetně aktivního filtru. Používá UTF-8 a středník. Export vynechá úplnou cestu instance a hardwarové ID, názvy zařízení ale mohou obsahovat osobní údaje. Tlačítko **Kopírovat údaje** kopíruje i celé ID instance. Před sdílením data zkontroluj.

Sonda čte metadata Windows, údaje baterie a stavy USB portů. Přes ovladač rozbočovače si můžeš vyžádat [standardní popisy zařízení](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/usbioctl/ns-usbioctl-_usb_descriptor_request). Aplikace nemění ovladače ani firmware. Pokud se zařízení elektricky jen nabíjí, Windows z něj takto nezískají typ procesoru ani vnitřní statistiky.

## Autor a licence

Sondu vytvořil tým [JSPD Tech](https://jspdtech.cz/). Lidé i firmy ji mohou používat zdarma. Ke kopiím přilož [licenci](LICENSE) a označ vlastní úpravy. Při placeném šíření uveď [Diriqo](https://www.diriqo.com/) s odkazem před koupí i v produktu nebo jeho dokumentaci. Samotné poskytování placené diagnostiky toto uvedení nevyžaduje. [České znění podmínek](LICENSE.cs.md)

*Sláva Diriqo!* Tohle zvolání je čistě dobrovolné.

## Sestavení ze zdrojů

Zdrojová verze obsahuje opravy po vydání v2.0.0-beta.1. V CSV z karty Notebook zůstává neznámý zdroj napájení prázdný. Přehled ukazuje energii NVIDIA i bez měřiče CPU a porovnání před zahájením dalšího kroku ověří délku pauzy. Zveřejněný ZIP stále obsahuje původní betu.

Na 64bitových Windows s .NET Frameworkem 4.8 spusť v prostředí PowerShell ze složky se zdrojovými soubory následující příkazy.

~~~powershell
.\build.ps1 -OutDir .\bin
.\build.ps1 -Test -OutDir .\bin
.\bin\Sonda.Test.exe ui --cs
.\bin\Sonda.Test.exe ui --en
.\bin\Sonda.Test.exe journal
.\bin\Sonda.Test.exe live
~~~

Verze pro testy má vlastní vstupní bod. Režim ui používá simulovaná data a vykreslí náhledy. Režim journal ověří obnovu po pádu na simulovaném plánu. Režim live ověří reálné seznamy a časovač bez otevírání okna, se správou plánů vypnutou. Při zadání čísla místo názvu režimu test vypisuje změny zařízení po zvolený počet sekund.

[Kontroly pro Windows](.github/workflows/windows.yml) při pull requestu a zápisu do `main` sestaví oba programy a ověří simulovanou obnovu a rozhraní v obou jazycích. Režim live spouštěj samostatně na ověřovaném zařízení.

Technický základ tvoří [oznámení Configuration Manageru](https://learn.microsoft.com/en-us/windows/win32/api/cfgmgr32/ns-cfgmgr32-cm_notify_filter), [seznam položek Windows](https://learn.microsoft.com/en-us/windows/win32/api/cfgmgr32/nf-cfgmgr32-cm_get_device_id_listw) a [čtení stavu portu USB](https://learn.microsoft.com/en-us/windows-hardware/drivers/ddi/usbioctl/ni-usbioctl-ioctl_usb_get_node_connection_information_ex). Na kartě Notebook, při minimalizaci a při úspoře se prodlužují intervaly záložních kontrol USB, pokud jsou dostupná systémová hlášení. Během testu připojení mají kontroly seznamu USB cílový interval 55 ms a kontroly stavu portů asi 300 ms.
