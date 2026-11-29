# TrayBattery

**Veja a bateria do seu mouse, fone e teclado sem fio direto na barra de tarefas do Windows 10 e Windows 11 — leve, sem anúncios e sem precisar instalar os softwares pesados das fabricantes.**

[![Windows 10 & 11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D6?style=flat-square&logo=windows)](https://github.com/rysumo/TrayBattery/releases/latest)
[![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4?style=flat-square)](https://dotnet.microsoft.com/download/dotnet/10.0)
[![License: MIT](https://img.shields.io/badge/License-MIT-22C55E?style=flat-square)](LICENSE)

![Preview do TrayBattery mostrando o menu Flyout e a barra horizontal](assets/preview.png)

---

## Download Rápido

Baixe a última versão pronta para usar na página oficial de Releases:

**[Baixar TrayBattery v1.1.0 no GitHub Releases](https://github.com/rysumo/TrayBattery/releases/latest)**

Escolha a opção ideal para o seu PC:

| Arquivo | Para quem é indicado | Pré-requisitos |
| :--- | :--- | :--- |
| **`TrayBattery-v1.1.0-win-x64-standalone.zip`** *(Recomendado)* | Basta extrair o `.zip` e dar duplo clique em `TrayBattery.App.exe` | **Nenhum** (funciona em qualquer Windows 10/11 64-bit) |
| **`TrayBattery-v1.1.0-win-x64-portable.exe`** | Versão compacta em arquivo único | Exige [.NET 10 Desktop Runtime (x64)](https://dotnet.microsoft.com/download/dotnet/10.0) |

> **Aviso sobre o Windows SmartScreen:** Como este é um projeto open-source independente sem certificado comercial pago de assinatura digital, o Windows pode exibir *"O Windows protegeu o computador"* na primeira abertura. Clique em **Mais informações** → **Executar assim mesmo**. Você pode conferir a integridade do arquivo comparando com o `SHA256SUMS.txt` da Release (`Get-FileHash .\TrayBattery.App.exe -Algorithm SHA256`).

---

## Como Usar (em 3 passos)

1. **Abra o `TrayBattery.App.exe`:** A barra horizontal com os periféricos conectados aparece automaticamente na barra de tarefas, ao lado do relógio/bandeja, junto de um ícone único na área de notificação.
2. **Clique com o botão esquerdo** na barrinha (ou no ícone da bandeja) para abrir o painel com **Conectados**, histórico **Offline** e botão para ocultar fones antigos que você não usa mais no dia a dia.
3. **Ative "Iniciar com o Windows"** no rodapé do painel para ele abrir sozinho sempre que você ligar o PC.

---

## Cores, Ícones e Alertas

| Cor | Significado | Regra |
| :--- | :--- | :--- |
| **Azul** (`#3B82F6`) | Carregando | Tem prioridade sobre qualquer porcentagem quando conectado ao cabo ou reportando carga |
| **Verde** (`#22C55E`) | Bateria cheia / alta | `90%` a `100%` |
| **Cinza neutro** | Uso normal | `16%` a `89%` (adapta automaticamente ao tema claro ou escuro da barra) |
| **Vermelho** (`#EF4444`) | Bateria baixa | `0%` a `15%` |

- **Notificações nativas do Windows (anti-spam):** Avisa em `<= 15%` (bateria baixa) e novamente em `<= 5%` (nível crítico). Não repete o aviso se a leitura oscilar (`15% <-> 16%`) — só rearmando quando você colocar para carregar ou a bateria passar de `25%`.
- **Ocultação em jogos e tela cheia:** A barra horizontal se esconde sozinha quando um jogo ou vídeo em tela cheia realmente cobre a barra de tarefas, reaparecendo assim que você volta para a área de trabalho.

---

## Dispositivos e Protocolos Suportados

| Tipo de Conexão | Exemplos | Como funciona |
| :--- | :--- | :--- |
| **Logitech HID++ 2.0 (2.4GHz)** | Mouses, teclados e headsets **Lightspeed**, **Logi Bolt** e **Unifying** (G Pro X Superlight, G305, MX Master/Keys, G Pro X) | Resolve o root feature `0x0000` e consulta `0x1004` (Unified Battery), `0x1000` e `0x1001` nos slots direto (`0xFF`) e multi-dispositivo (`0x01..0x06`) sem G HUB |
| **Razer HyperSpeed (2.4GHz)** | Viper V2/V3 Pro, DeathAdder V3 Pro, Basilisk e periféricos Razer HyperSpeed | Envia Feature Reports de 90 bytes (`0x07/0x80` e `0x07/0x84`) com validação CRC XOR e supressão de falso `0%` quando o mouse está desligado, sem Synapse |
| **CompX / Nordic 2.4GHz** | **VXE R1**, **VGN Dragonfly**, **ATK**, **Kysona**, **Darmoshark**, **Zaopin** e Attack Shark (`VID 0x3554` / `0x373B`) | Consulta pacote HID de 17 bytes (`0x08/0x04` + checksum `0x55`) mantendo a última leitura conhecida durante repouso do mouse |
| **Headsets 2.4GHz (USB Dongle)** | **SteelSeries** (Arctis 7, 7+, Nova 7 / Gen 2), **HyperX** (Cloud II Wireless, Cloud Alpha Wireless, Cloud Flight) e **Corsair** (Void / Void Pro / Void Elite / HS70) | Protocolos HID nativos via dongle USB com detecção de headset desligado, carregamento e normalização de níveis discretos ou tensão sem GG, NGENUITY ou iCUE |
| **Attack Shark X11 (2.4GHz / Cabo)** | Receptor `1D57:FA60` e cabo USB `1D57:FA55` | Leitura compartilhada (`FILE_SHARE_READ \| FILE_SHARE_WRITE`) na interface de eventos sem interferir no cursor e unificação automática ao plugar o cabo para carregar |
| **Bluetooth Clássico (HFP)** | Redmi Buds, Lenovo XT80, AirDots, fones BT em geral | Lê `DEVPKEY_Device_BatteryPercentage` correlacionando pelo MAC real para evitar falsos positivos quando o fone está guardado no estojo |
| **Bluetooth Low Energy (BLE GATT)** | Teclados, mouses e headsets BLE modernos | Consulta o GATT Battery Service (`0x180F`: nível `0x2A19` e estado de carregamento `0x2A1A`), com fallback PnP |
| **USB HID Power Device** | Headsets, controles e teclados com dongle USB padrão (`UsagePage 0x84`/`0x85`) | Lê capacidade restante e flags nativas `Charging` / `ACPresent` |

---

## Perguntas Frequentes (FAQ)

<details>
<summary><strong>Meus fones Bluetooth estão no estojo, por que aparecem em "Offline"?</strong></summary>

Fones intra-auriculares (TWS) desligam o rádio Bluetooth ao entrar no estojo para economizar bateria. O Windows guarda em cache a última porcentagem lida, mas o TrayBattery verifica o estado real de conexão pelo endereço MAC para não mostrar fones desligados na sua barra de tarefas.
</details>

<details>
<summary><strong>Funciona no Windows 10?</strong></summary>

Sim. O aplicativo tem suporte oficial para **Windows 10 (versão 2004 / build 19041 ou superior)** e **Windows 11**, adaptando cantos de janela, notificações Toast e posicionamento do Flyout mesmo se a sua barra de tarefas estiver no topo, embaixo ou nas laterais da tela.
</details>

<details>
<summary><strong>Os ícones da bandeja não aparecem ao lado do relógio, onde estão?</strong></summary>

Na barra de tarefas você verá a barra horizontal com `[ícone] %` logo ao lado da área de notificação. O ícone único de âncora pode ficar dentro da setinha `^` (*Mostrar ícones ocultos*) até você arrastá-lo para fora caso queira deixá-lo visível também.
</details>

<details>
<summary><strong>Interfere no mouse em jogos competitivos ou anti-cheats?</strong></summary>

Não. Coleções HID primárias de mouse (`0x01:0x02`) e teclado (`0x01:0x06`) nunca são abertas pelo aplicativo, e toda leitura de telemetria usa abertura compartilhada não bloqueante (`FILE_SHARE_READ | FILE_SHARE_WRITE`).
</details>

---

## Compilar a partir do Código-Fonte (Desenvolvedores)

### Pré-requisitos
- Windows 10 (build `19041+`) ou Windows 11
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)

### Verificar Build Estrito e Testes (`xUnit`)
```powershell
powershell -ExecutionPolicy Bypass -File .\scripts\verify.ps1
```

### Publicar Executável Único
```powershell
# Versão leve (requer .NET 10 Desktop Runtime)
dotnet publish .\src\TrayBattery.App\TrayBattery.App.csproj `
  -c Release -r win-x64 --self-contained false `
  -p:PublishSingleFile=true -o .\publish

# Versão standalone (sem dependências externas)
dotnet publish .\src\TrayBattery.App\TrayBattery.App.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o .\out\standalone
```

### Comandos CLI Úteis
```powershell
# Diagnóstico rápido em JSON dos periféricos detectados agora
.\publish\TrayBattery.App.exe --diagnose

# Gerar imagem de preview do Flyout e da barra horizontal
.\publish\TrayBattery.App.exe --render-preview .\preview-out.png
```

### Estrutura SDD
```text
specs/tray-battery.spec.md        # Especificação formal (SDD Camada 1)
src/TrayBattery.Core/             # Domínio puro, contratos, máquinas de estado e parser HID
src/TrayBattery.Infrastructure/   # Win32 CfgMgr32, WinRT BLE GATT, SetupAPI/HID e persistência
src/TrayBattery.App/              # Flyout Fluent WPF, TaskbarStripWindow e orquestrador
tests/TrayBattery.Tests/          # Suíte automatizada xUnit
```

---

## Licença

Distribuído sob a licença [MIT](LICENSE).
