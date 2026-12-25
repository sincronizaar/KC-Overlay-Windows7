# KC Overlay Native Win7 — v2.0 alpha.1

**Primeira compilação experimental.** Não substitui a v1.0 publicada. A compilação e os testes C# precisam ser executados no GitHub Actions. Testes reais com Windows 7 e MushMC ainda pendentes.

## Ambiente

- Windows 7 SP1 x64, com .NET Framework **4.8** (não o 4.8.1).
- Não usa WebView2, Node, navegador embutido ou Rust em execução.
- O HTTPS exige TLS 1.2 e cadeia de certificados válida; não desative a validação de certificados.
- O Windows 7 está fora de suporte. Não execute como administrador; o programa não precisa de privilégios elevados.

## Como testar

1. Execute o arquivo da pasta extraída do artifact, mantendo o .exe.config junto se existir.
2. Abra o CMClient/Minecraft em modo janela e entre no Mush.
3. Verifique o indicador do log. Se a seleção automática não corresponder ao client, clique em **Selecionar log** e escolha o latest.log real do client.
4. Teste **Consultar nick**, usando seu próprio nick.
5. Mude o modo de estatísticas e verifique se os valores mudam sem consultar novamente.
6. No lobby de BedWars, teste /block + espaço + TAB; repita no lobby de Duels. No jogo, verifique eventos de entrada/saída e troca de sala. A lista deve receber as mudanças que o servidor registra no log.
7. Faça uma sequência de partidas e confira se ainda é possível mover a janela, selecionar linhas e trocar de modo enquanto há consultas.
8. Abra o Gerenciador de Tarefas e registre RAM/CPU em repouso e com lista carregada; o consumo ainda não foi medido.
9. Se houver problemas, clique em **Diagnóstico** para copiar um resumo sem nicks ou chat. Se não houver eventos de lobby, compartilhe somente as linhas relevantes do latest.log, após ocultar informações privadas.

A lista é marcada como parcial até receber uma lista explícita. Não inventa jogadores nem promete atualização automática quando o servidor não registra a presença ou mudanças de jogadores no log. /block + TAB ou /jogando continuam disponíveis para sincronização inicial. A consulta manual pode adicionar uma linha; ela pode desaparecer quando chega a próxima lista de sala. O botão Atualizar stats consulta de novo os perfis conhecidos, não descobre nomes novos.

## Arquitetura

- Interface WinForms nativa com controles padrão e tabela ordenável.
- Leitura incremental em tarefa separada; acompanha truncamento/rotação e permite origem manual. Não espera requisições HTTP.
- No máximo 2 consultas simultâneas e intervalo global de 1,25s entre inícios; cache de até 256 perfis (2 min para perfis válidos), limite de 200 linhas.
- Timeout HTTP de 12s; espera após 429 ou confirmação de limite esgotado; não ignora certificados HTTPS. Respostas velhas de jogadores removidos não reabrem linhas.
- Dados ausentes aparecem como "—"; falhas não são classificadas como /nick. W/L é vitórias/derrotas, não porcentagem.
- Modos baseados no esquema do original: BedWars (7 variações), The Bridge, Fireball Fight, Bed Fight, UHC, SkyWars. Modos adicionais (incluindo Sumô e MegaBW específicos) dependem de confirmação do esquema da API.
- Diagnóstico manual; não transmite logs para terceiros ou grava chat remotamente.

## O que ainda falta

A cobertura automática dos lobbies depende de amostras reais de log. A versão alpha não inclui skins, marcação de jogadores, atualização automática de executável, detecção de possíveis cheaters, atalhos globais ou todas as configurações do original. Não mede consumo e não garante ausência de congelamentos. Primeiro será validado o núcleo; as demais funções podem voltar depois.

## GitHub Actions (branch de desenvolvimento)

- Use a branch `v2.0-dev` criada a partir de `main`.
- Envie a pasta inteira `native-win7` para a raiz dessa branch.
- Crie `.github/workflows/build-win7-native.yml` **nessa branch** com o conteúdo do arquivo `native-win7/build-win7-native.yml`.
- O push do workflow dispara a compilação. Em Actions, selecione **Build KC Overlay Native Win7**, veja os testes e baixe o artifact **KC-Overlay-Native-Win7-2.0-alpha.1**.
- Não publique como release definitiva até os testes no Windows 7.

Licença GPL-3.0. Veja NOTICE.md para autoria original e alterações.
