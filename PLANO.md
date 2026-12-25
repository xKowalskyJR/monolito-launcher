# Monólito Launcher: plano

Launcher de jogos em tela cheia, no estilo da tela inicial do PS5, para Windows 11.

## O que você pediu
- Parecido com o PS5 (imagem de referência: fileira de capas no topo, fundo em tela cheia, logo, botão Jogar, tempo jogado).
- Fluido.
- **Diferente do Big Picture:** Alt+Tab volta para o PC normal. Nada de tela cheia exclusiva nem "sempre por cima".
- Controle PS4/PS5, controle Xbox, teclado e mouse.
- Jogos importados da Steam e da Epic, mais cadastro manual.
- Capas automáticas, sons e música, abrir com o Windows, menu de energia.
- Versões no git.

## Base escolhida
Projeto próprio em **C# (.NET 9) + WebView2**, com a interface em HTML/CSS/JS.

Pesquisados no GitHub: arisqz/PS5-GameLauncher (AGPL, completo, mas exige Rust e ferramentas C++),
SvenGDK/OrbisPro (arquivado, estilo PS4), dumbie/ctrlui e temas PS5 para o Playnite. Nenhum código foi copiado.
Ícones, sons e música são originais. Nada da Sony é distribuído.

## Arquitetura
```
src/Monolito/            app Windows (janela, biblioteca, execução dos jogos)
src/Monolito/wwwroot/    interface (roda também no navegador, com dados de demonstração)
design/                testes de layout
dist/                  programa pronto (Monolito.exe)
dados: %LOCALAPPDATA%\MonolitoLauncher  (library.json, settings.json, art\)
```
A interface fala com o app por mensagens JSON (`postMessage`).

## Telas
1. Abertura animada
2. Início (abas Jogos e Mídia) igual à referência
3. Biblioteca em grade
4. Opções do jogo (jogar, editar, favoritar, capas, ocultar)
5. Cadastrar/editar jogo (com teclado virtual para o controle)
6. Busca
7. Configurações
8. Central de controle (energia, ir para a área de trabalho)

## Controles
| Ação | PS / Xbox | Teclado |
|---|---|---|
| Navegar | direcional / analógico | setas |
| Confirmar | ✕ / A | Enter |
| Voltar | ○ / B | Esc |
| Buscar | □ / X | F |
| Opções | △ / Y ou Options | O |
| Trocar aba | L1 R1 / LB RB | Q E |
| Central de controle | PS / Guide | Home |
| Voltar ao launcher de qualquer lugar | — | Ctrl+Alt+Home |

O controle só é lido com o launcher em foco, para não mexer nele enquanto você joga.

## Fluidez
Animações só com `transform` e `opacity`, imagens pré-carregadas, janela minimizada enquanto o jogo roda.

## Versões
| Tag | Conteúdo |
|---|---|
| v0.1.0 | plano e testes de layout |
| v0.3.0 | interface, app Windows, Steam, Epic, cadastro manual, autoteste |
| v1.0.0 | testes de controle e fluidez |
| v1.1.0 | nome Monólito, controle direto com touchpad, atualização pelo launcher |

## Como saber que está pronto
- Compila sem avisos.
- Autoteste do app passa (leitura de Steam/Epic, salvar e carregar biblioteca, navegação).
- Capturas de tela do app real conferidas com a referência.
