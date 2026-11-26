# Padrões do projeto

## Páginas da Central e Administração

- Reutilizar `src/web/src/components/PageHeading.vue` para ícone, título, descrição e ações da página. Manter o nome da página em `meta.pageTitle` nas rotas para orientar a navegação superior.
- Concentrar o visual compartilhado das páginas em `src/web/src/workspace.css`, preservando os estilos das modais em `dialogs.css`. Não apresentar números, indicadores ou funcionalidades sem dados reais ou permissões de acesso.
- Em telas pequenas, recolher a navegação lateral, manter os filtros utilizáveis e permitir a rolagem das tabelas dentro do painel, sem alargar a página.
- Exibir a situação `pending` dos pedidos como `Aguardando` nos filtros, listagens, detalhes e mensagens.

## Modalidades de venda

- Exibir `Carga` como nome da modalidade que entrega um cheio e recolhe um vazio, inclusive no catálogo, nos pedidos e no histórico. Manter os identificadores técnicos `exchange` e `exchangePrice` para compatibilidade com os dados existentes.

## Menus e cabeçalhos

- Usar iniciais maiúsculas nas palavras principais dos menus e títulos de páginas, seções e modais: `Estoque por Filial`, `Equipe e Acessos`, `Visão Geral`, `Central de Distribuição`.
- Manter artigos, preposições e conjunções internas em minúsculas (ex.: `de`, `da`, `do`, `das`, `dos`, `por`, `e`, `à`). Preservar marcas, siglas e nomes cadastrados.
- Aplicar o padrão no texto, sem `text-transform: capitalize`. Descrições, mensagens e frases de apresentação seguem a escrita normal.

## Modais

- Reutilizar `src/web/src/components/AppDialog.vue` em todas as modais.
- Manter o visual compartilhado em `src/web/src/dialogs.css`. Informar um ícone contextual em `AppDialog`; usar `tone="danger"` nas confirmações de ações destrutivas.
- Estruturar o conteúdo com `.company-form`, área rolável `.dialog-body.company-form-fields` e rodapé `.dialog-actions.company-form-actions`, para manter cabeçalho e ações visíveis. Usar `.dialog-section` para agrupar formulários longos sem alterar a ordem de navegação.
- O fechamento manual deve ocorrer somente pelo botão X ou por Cancelar. Não fechar ao clicar fora da janela ou pressionar Esc; preservar os dados preenchidos nessas situações.
- Desabilitar os botões de fechamento enquanto a operação estiver sendo salva. A conclusão bem-sucedida de uma ação pode encerrar a modal conforme seu fluxo.

## Valores monetários

- Usar o padrão brasileiro em todos os campos monetários: vírgula decimal, ponto para milhar e duas casas decimais (ex.: `120,00`, `1.200,50`).
- Na central Vue, reutilizar `src/web/src/components/MoneyInput.vue` nos campos de edição e os helpers de `src/web/src/price.ts` para conversão e exibição. O componente formata ao sair do campo, mantendo a digitação natural em reais.
- Mostrar BRL com `formatPrice` em listagens e resumos. Informar a moeda no rótulo do campo.
- Enviar valores numéricos à API, sem símbolos de moeda ou separadores de apresentação. No backend, manter `decimal` e colunas PostgreSQL `numeric`.
- Separar formatação de regra de negócio: preços de venda devem ser positivos; outros valores devem seguir a validação específica de sua operação. Não transformar valor inválido em zero ou arredondar silenciosamente entradas com mais de duas casas decimais.
