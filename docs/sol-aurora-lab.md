# NativoAgent.NET + Sol no Aurora (protótipo)

O Aurora 0.6 é um kernel próprio i386, não o appliance Ubuntu JI. Neste
recorte, o NativoAgent roda no host e chama o compilador oficial Sol da
branch `lab/aurora-conflict-20261201` do SolOS (revisão validada `2b6c78d`).
O comando gera LLVM IR para `i386-unknown-none-elf`; não instala .NET no
Aurora, não executa o módulo e não altera o Explorer ou a ISO padrão.

## Teste local

Com .NET 10 e Python 3, a partir da raiz do NativoAgent.NET (substitua os
caminhos pelos do seu host):

```text
dotnet build src/NativoAgent/NativoAgent.csproj
dotnet src/NativoAgent/bin/Debug/net10.0/nativoagent.dll sol compile "<python-executavel>" "<aurora/sol/solc.py>" "<aurora/sol/workbench.sol>" "<caminho-novo/workbench.ll>"
"<python-executavel>" tests/NativoAgent.CliTests/smoke-sol.py src/NativoAgent/bin/Debug/net10.0/nativoagent.dll "<aurora/sol>"
```

O diretório de saída precisa existir e o arquivo ainda não pode existir.
A Bancada deve produzir o literal `0x4e45504f` (`OPEN`). Sintaxe inválida e
`u32` fora do intervalo devem falhar sem publicar o arquivo de saída.
Use apenas um Python e um `solc.py` locais de confiança: `-I` não é uma
sandbox. O subcomando é manual, não configura um provedor e não é registrado
como ferramenta do agente. Não é necessário fornecer credenciais.

## Validação em VM

Numa cópia limpa do Aurora `2b6c78d`, com Make, GCC, LLVM 18, GRUB BIOS,
xorriso e QEMU, copiar o `.ll` **produzido pela CLI** para um diretório de
build novo, antes de rodar o Makefile:

```sh
cd aurora
build=$(mktemp -d)
cp /caminho/do/workbench.ll "$build/workbench-sol.ll"
make BUILD="$build" LLC=llc-18 test-sol smoke-sol
```

Passou no QEMU/BIOS (VM sem rede nem disco): negar gerou o recibo `denied`
sem executar; aprovar executou o módulo em modo usuário e o kernel releu
`OPEN`, gerando o recibo `resolved`. Mantenha a ISO alternativa, o IR e o log do build/VM como evidência local.
O NativoAgent não rodou dentro do Aurora. A integração separada da prévia
Sol com o controle de revisão do Explorer não faz parte deste teste.
