# Criar plugins do Nexus

A partir do Nexus 1.0.12, o formato recomendado e `Nexus.Plugins.MeuJogo`. O arquivo `MeuJogo.cs` deve declarar a classe publica `MeuJogo` dentro de `namespace Nexus.Plugins`.

O modelo original em `plugin-template` usa `using Nexus;` e `using Nexus.Engine;`. Preencha `jogo.json` e execute `Gerar-Plugin.cmd` para gerar o codigo e o ZIP de importacao sem baixar plugins de outras pessoas. Leia o LEIA-ME do modelo antes de configurar o servidor dedicado.

## Tipos disponiveis

| Tipo | Uso |
| --- | --- |
| `Nexus.Plugin` | Metadados do plugin |
| `Nexus.ServerConfig` | Configuracao da instancia, recebida no construtor |
| `Nexus.ServerPath` | Caminhos locais; `GetServerFiles(id)`, `GetServerConfigs(id)`, `GetServerCache(id)`, `GetBackups(id)`, `GetPlugins()` e `GetLogs()` |
| `Nexus.ServerConsole` | Console do servidor |
| `Nexus.Engine.SteamCmdAgent` | Instalacao e atualizacao de servidores distribuidos por SteamCMD |

O construtor do plugin recebe `Nexus.ServerConfig`. Durante a leitura dos metadados o valor pode ser `null`, portanto o construtor deve tolerar esse caso. Ao iniciar uma instancia, leituras e alteracoes das propriedades usam a configuracao real do servidor.

Defina `MinimumNexusVersion` como `1.0.12` ou superior no catalogo para plugins que usam esses tipos. O gerador ja faz isso. Cada jogo ainda exige seus proprios App ID, executavel, argumentos e arquivos de configuracao.

## Compatibilidade

O carregador procura primeiro `Nexus.Plugins.<Classe>` e aceita o formato antigo como alternativa. Plugins existentes podem continuar com o namespace, tipos e construtores antigos, sem alterar o codigo. Tambem e possivel migrar apenas o namespace inicialmente e manter os tipos antigos ate adaptar o plugin inteiro.

Os nomes internos legados do aplicativo continuam presentes para preservar essa compatibilidade. O modelo novo usa somente os nomes do SDK Nexus.

## Validacao

`build-tools/Test-PluginSdk.ps1` compila exemplos pelo carregador real do programa e verifica os dois formatos, a prioridade do namespace Nexus, o repasse da configuracao e o modelo gerado. Instalacao e inicializacao reais de cada servidor de jogo devem ser validadas separadamente.
