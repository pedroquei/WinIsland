# WinIsland

Uma **Dynamic Island nativa para Windows**, desenvolvida em **C# + WinUI 3 (Windows App SDK)**, com animações fluidas por composição, efeito de blur ao vivo e integração direta com mídia, notificações e eventos do sistema.

---

## Download (Instalador Windows)

Baixe a versão mais recente do instalador para Windows (x64) na página de Releases do GitHub:

- **[Baixar Instalador Windows (.msix / Latest Release)](https://github.com/pedroquei/WinIsland/releases/latest)**

> **Requisitos:** Windows 10 (build 19041+) ou Windows 11 (x64).

---

## Recursos

- **Ativação por alça superior (Hover)**: permanece oculta no topo da tela e surge suavemente ao aproximar o cursor da área superior central (tamanho e visibilidade da alça configuráveis).
- **Relógio, Clima e Mini Calendário**:
  - Exibe hora/data do sistema e temperatura/condição climática atual.
  - Ao clicar no relógio, abre o **Mini Calendário** mensal interativo.
  - Ao clicar no clima, abre os **Detalhes do Clima** (sensação térmica, mínima/máxima, chuva, umidade e vento) com busca de cidade integrada.
- **Reprodutor de Mídia**:
  - Integra-se ao controle de mídia do Windows (SMTC), incluindo players nativos, navegadores e apps sincronizados.
  - Modo compacto com capa circular, título rolante e controles rápidos, além de modo expandido com barra de progresso interativa e visualizador de áudio.
  - Extrai automaticamente as cores da capa do álbum (com opção de aplicar o tema geral do player à ilha).
- **Central de Controles**:
  - Acesso rápido a **Volume**, **Brilho da tela**, **Área de transferência**, **Relógio**, **Calculadora**, **Captura de tela (Print)**, **Gravador de voz**, **Bloquear**, **Não perturbe**, **Wi-Fi**, **Bluetooth**, **Saída de áudio**, **Pasta de gravações** e **Ajustes**.
  - Cabeçalho com atalhos diretos de **Relógio** e **Clima**, suporte a rolagem do mouse entre páginas e estilo de ícones configurável (*Colorido*, *Neutro* ou *Destaque*).
- **Notificações e Alertas de Sistema**:
  - Exibe notificações do Windows com ícone do aplicativo de origem e duração configurável.
  - Alertas em pílula para carregador conectado/desconectado, economia de energia, bateria baixa, internet, Bluetooth e saída de áudio (com opção de ocultar a ilha durante alertas de status).
- **Personalização completa**:
  - Estilo **Pílula** ou **Notch**, 3 estilos de animação (*Gota*, *Deslize*, *Zoom*), blur ao vivo, transparência, bordas, sombras, dimensões, cor de destaque personalizada ou extraída do papel de parede do Windows.
  - Dados e preferências salvos localmente por usuário em `%LocalAppData%\WinIsland` (ou `LocalFolder` quando empacotado em MSIX).

---

## Compilar a partir do código-fonte

### Pré-requisitos

- [.NET 10 SDK](https://dotnet.microsoft.com/download)
- [Windows App SDK / WinUI 3](https://learn.microsoft.com/windows/apps/windows-app-sdk/)
- [WinApp CLI](https://github.com/microsoft/WinAppCli) (opcional, recomendado para execução com identidade MSIX e empacotamento)

### Comandos

```powershell
# Compilar (Debug x64)
dotnet build -c Debug -p:Platform=x64

# Compilar (Release x64)
dotnet build -c Release -p:Platform=x64

# Executar com identidade de pacote (via WinApp CLI)
winapp run . --arch x64

# Gerar pacote MSIX
winapp package
```
