# Créditos e licença

KC Overlay Native Win7 — reescrita experimental iniciada em 25/12/2026 por sincronizar, destinada ao projeto https://github.com/sincronizaar/KC-Overlay-Windows7.

Base de referência: KC Overlay de jafkc2 (versão 0.12.4, commit 301d7093951a265ff3c7e4a8c5ef8262e39d95b1), https://github.com/jafkc2/KC-Overlay.

Os formatos de logs do Minecraft e os campos públicos das estatísticas do Mush foram adaptados a partir do projeto original. A interface e a arquitetura foram reimplementadas em C# / Windows Forms, em 25/12/2026. Não é uma versão oficial nem uma publicação aprovada pelo desenvolvedor original. O código e as adaptações são distribuídos sob GNU GPL-3.0; consulte LICENSE. Preserve os créditos, a licença e o código-fonte correspondente à compilação distribuída.

Não utiliza o atualizador do projeto original, não injeta código no jogo e não lê memória de outros processos. Somente lê o log local selecionado e consulta os perfis públicos pela API do Mush.

**Alpha 2 (25/12/2026):** interface nativa compacta redesenhada, cores dos campos de perfil, indicador de possível /nick e fila com orçamento de requisições. O núcleo de leitura dos logs foi preservado.
