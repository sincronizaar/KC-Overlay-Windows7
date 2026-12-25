# KC Overlay Native Win7 — v2.0 alpha.2

Versão experimental, ainda não é a release definitiva. A alpha.1 foi testada pelo usuário no Windows 7, com consumo observado de aproximadamente 55 MB de RAM e interface responsiva. Os resultados da alpha.2 ainda não foram medidos.

## Mudanças

- Janela WinForms opaca, compacta e sem a barra de título azul do Windows; arraste pelo título, minimize ou feche pelos botões.
- Tema escuro, tabela sem grade pesada, cores de rank, nível, clã e estatísticas. Vitórias e derrotas ficam em Opções ou nos detalhes (duplo clique).
- Campo de consulta escuro, seleção de modo e opções em menus. Cabeçalhos da tabela ordenam seus valores.
- Quatro consultas simultâneas no máximo, inícios separados por pelo menos 250 ms. O mesmo limite sustentado conservador de 48 inícios de consulta por janela móvel de 60 segundos da alpha.1 foi mantido. Respeita o cabeçalho disponível `x-ratelimit-remaining` e Retry-After/429; o limite real é definido pelo Mush, não pela aplicação.
- Cache de perfis válidos por quatro minutos; o botão Atualizar força nova consulta dentro do limite.
- **NICK?** em amarelo: o nome existe na lista do jogo, mas a API retornou perfil indisponível ou não encontrado. É apenas hipótese, não prova de uso de /nick. Erro HTTP, falha de rede e ausência de estatísticas que não correspondem a esse caso permanecem separados.
- Mesma leitura incremental de logs, mesma versão do .NET Framework e HTTPS com validação de certificados.

## Ambiente

Windows 7 SP1 x64 com .NET Framework **4.8** (não 4.8.1). Não usa WebView2, Node ou Rust em execução. O Windows 7 está fora de suporte. Não execute como administrador.

## Compilar a alpha.2

1. Na branch `v2.0-dev`, envie a pasta inteira `native-win7` substituindo os arquivos correspondentes. Não delete o projeto Rust original.
2. Edite o workflow `.github/workflows/build-win7-native.yml` na mesma branch: altere o nome do artifact para `KC-Overlay-Native-Win7-2.0-alpha.2`, ou copie o workflow completo presente em `native-win7/build-win7-native.yml`.
3. Abra Actions e acompanhe a execução mais recente, após os dois commits. Os testes de regressão são executados antes da compilação.
4. Baixe e extraia o artifact. Execute `KC-Overlay-Windows7-Native.exe` com o arquivo .exe.config na mesma pasta, se presente.

## Testes reais

- Confirme que o título diz 2.0 alpha 2; verifique que a janela não fica preta, pode arrastar, minimizar, consultar e continuar clicando durante o carregamento.
- Compare uma lista nova de 40–50 nicks com alpha.1: inicie a medição quando fizer /block + espaço + TAB. Não execute as duas versões juntas (elas compartilham o limite da API). Anote duração, memória e se houve espera pela API.
- Teste nicks conhecidos, possível /nick, consulta manual inválida e jogadores sem dados no modo. O indicador NICK? é somente uma hipótese.
- Teste lobbies de BedWars e Duels, trocas de sala e entradas/saídas. A lista depende dos eventos do log do jogo. /block + TAB ou /jogando ainda é necessário quando o servidor não informa a lista.
- Teste a escolha de modo, os cabeçalhos de ordenação, Opções, duplo clique e Atualizar.
- Em caso de bug, use Opções > Copiar diagnóstico (não contém nicks ou chat). O consumo da alpha.2 e a rapidez dependem do PC, da rede e do limite da API.

## Limitações da alpha

A versão ainda não inclui skins, marcações, atalhos globais, atualizador, Sumô/MegaBW separados ou todas as funcionalidades da original. Não promete ausência de congelamentos sem testes reais. A aplicação não injeta código no Minecraft, não lê memória de processos e não envia os logs a terceiros. A consulta usa somente a API de perfis públicos do Mush.

Licença GPL-3.0. Veja NOTICE.md para autoria original e modificações.
