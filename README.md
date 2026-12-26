# Monólito

Um launcher de jogos em tela cheia para Windows, com a cara da tela inicial do PS5. Fiz para ligar o PC, pegar o controle e escolher o jogo. Não prende você nele: Alt+Tab volta para o Windows normalmente.

## Como usar

1. Baixe o `Monolito-portable.zip` na [última release](https://github.com/xKowalskyJR/monolito-launcher/releases/latest).
2. Extraia numa pasta qualquer e abra o `Monolito.exe`.
3. Na primeira vez, escolha nome e foto e clique em "Continuar e procurar jogos".

Precisa de Windows 10 ou 11. Não precisa instalar o .NET. O programa não é assinado, então o Windows pode reclamar na primeira vez que abrir.

## Jogos

Os da Steam e da Epic aparecem sozinhos. Os outros você adiciona pela Biblioteca (último quadrado da fileira), em "Cadastrar jogo", escolhendo o `.exe` ou o atalho. Se o jogo tiver um launcher próprio, dá para cadastrar os dois.

O tempo jogado é contado mesmo se você deixar o Monólito configurado para fechar quando o jogo abre.

## Capas

São buscadas sozinhas quando o nome do jogo bate. Se vier errada, vá em Opções e "Buscar capas na internet", ou use uma imagem sua.

Para ter mais opções, principalmente de jogos fora da Steam, crie uma chave grátis no [SteamGridDB](https://www.steamgriddb.com/profile/preferences/api) e cole nas Configurações.

## Controles

Funciona com DualSense, DualShock 4, Xbox e teclado. Os ícones da tela mudam conforme o que você estiver usando.

| Ação | PS / Xbox | Teclado |
|---|---|---|
| Navegar | direcional ou analógico | setas |
| Confirmar | ✕ / A | Enter |
| Voltar | ○ / B | Esc |
| Buscar | □ / X | F |
| Opções | △ / Y | O |
| Central (desligar, fechar) | PS ou Share | Home |
| Voltar para o launcher | segurar PS por 1 s | Ctrl+Alt+Home |

No controle Xbox, o botão Guide costuma abrir a Game Bar, então use o View. No DualSense dá para navegar pelo touchpad. Por Bluetooth, se algum jogo antigo deixar de reconhecer o controle depois de abrir o launcher, desligue e ligue o controle.

## Atualizações

Quando abre, o Monólito vê se saiu versão nova, baixa e reabre já atualizado. Dá para desligar nas Configurações.

## Seus dados

Jogos, perfil e capas ficam em `%LOCALAPPDATA%\MonolitoLauncher`, só no seu PC. Atualizar não apaga nada.
