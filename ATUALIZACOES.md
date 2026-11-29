# Atualizacoes do Nexus: arquivo privado e software publico

Desde a 1.0.11, o repositorio tecnico `ElorinDev/nexus-server-manager-updates` e privado. Ele guarda codigo-fonte e registros de publicacao. O aplicativo distribuido nao acessa esse repositorio e nao inclui credenciais do GitHub.

O repositorio publico `ElorinDev/nexus-server-manager` oferece somente o ZIP do software como anexo de cada release. O pequeno arquivo `updates/latest.json` anuncia versao, notas, endereco do ZIP, tamanho e hashes SHA-256 dos cinco arquivos do programa. Ele nao contem o codigo-fonte do aplicativo.

## Migracao inicial

Instalacoes 1.0.10 ou anteriores consultam diretamente o repositorio tecnico antigo. Como ele se tornou privado, instale o ZIP 1.0.11 uma vez: pare os servidores, feche o Nexus e copie os cinco arquivos para a instalacao existente. Preserve servers, configs, plugins, backups, logs, .nexus-updates e .nexus-plugins.

A 1.0.11 migra automaticamente a configuracao antiga para o feed publico. O campo do repositorio continua oculto. Depois dessa migracao, as atualizacoes voltam a ser feitas em Ajuda > Atualizacoes do Nexus sem login.

## Publicar uma versao

1. Aumente AssemblyVersion e AssemblyFileVersion, compile com Compilar.cmd e gere o ZIP com Empacotar.cmd.
2. Autentique o GitHub CLI como proprietario dos dois repositorios.
3. Execute o publicador com o diretorio do programa e as notas. Use AdditionalAssets para o codigo-fonte e hashes: eles sao enviados somente ao repositorio privado.

```powershell
.\build-tools\Publicar-Atualizacao.ps1 `
  -ProgramDirectory 'C:\publicacao\Nexus-Server-Manager-1.0.11' `
  -ReleaseNotesFile 'C:\publicacao\novidades.txt' `
  -OutputDirectory 'C:\publicacao\canal-1.0.11' `
  -AdditionalAssets @('C:\publicacao\Nexus-Server-Manager-Fonte-1.0.11.zip') `
  -Publish
```

Sem Publish, o comando apenas valida o ZIP e gera o feed local. Use uma pasta nova para cada tentativa. InitializePrivateChannel e reservado a primeira migracao: permite iniciar com o repositorio tecnico publico e o torna privado depois de verificar o download publico. Nas proximas publicacoes, o repositorio tecnico deve estar privado desde o inicio.

O publicador valida que o ZIP corresponde aos cinco arquivos compilados. Ele publica o ZIP, atualiza o feed publico e verifica o download anonimo por SHA-256. So depois de confirmar a privacidade do arquivo tecnico envia o codigo-fonte e registros privados. Se essa ultima etapa falhar, o software publico continua disponivel; confira o rascunho privado antes de repetir a publicacao.

## Integridade, dados e recuperacao

O Nexus baixa um ZIP por atualizacao, confere seu SHA-256 e verifica os nomes, tamanhos e hashes de todos os arquivos internos. Somente arquivos do programa podem ser substituidos; arquivos extras, duplicados e caminhos de dados sao rejeitados. Apenas arquivos alterados sao preparados para substituicao.

Pare os servidores antes de aplicar. O processo de troca continua separado do Nexus. Os originais ficam em .nexus-updates/history e Restaurar anterior usa esse backup. Falhas durante a troca tentam restaurar os arquivos substituidos. Encerramento forcado ou falta de energia podem exigir recuperacao manual pelo historico.

## Plugins

Plugins > Baixar plugins consulta o catalogo publico em https://github.com/ElorinDev/nexus-server-manager/tree/main/plugins. Os plugins tem versoes independentes do programa, licencas proprias e instrucoes em catalog/plugins/README.md. Eles continuam publicos conforme o modelo do catalogo.

## Testes

Test-Updates.ps1 cobre o feed e ZIP publico, integridade, rejeicao de caminhos, migracao de preferencias, troca, backup e restauracao. Test-PublicChannel.cs exercita download e aplicacao reais em uma pasta isolada, seguida de restauracao. Test-PluginCatalog.ps1 cobre o catalogo de jogos. Nao use uma instalacao com dados reais como pasta de testes.