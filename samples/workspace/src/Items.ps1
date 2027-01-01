function Get-ItemTitles {
    param([object[]]$Items)

    foreach ($item in $Items) {
        $item.Title
    }
}
