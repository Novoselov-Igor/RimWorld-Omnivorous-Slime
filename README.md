# Omnivorous Slime · RimWorld 1.7

Всеядная слизь — новый ксенотип для Big and Small. Проект в разработке. [План механик](docs/Design.ru.md).

## Зависимости

Нужны RimWorld 1.7, Biotech, [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077) и три мода RedMattis.

1. [Big and Small – Framework](https://steamcommunity.com/sharedfiles/filedetails/?id=2925432336)
2. [Big and Small – Genes & More](https://steamcommunity.com/sharedfiles/filedetails/?id=2920751126)
3. [Big and Small – Slimes](https://steamcommunity.com/sharedfiles/filedetails/?id=3027202907)

Загрузите Omnivorous Slime после них. [Divine Bio](https://steamcommunity.com/sharedfiles/filedetails/?id=3853237872) нужен только для взаимодействия с роем. Игра и сторонние моды устанавливаются отдельно.

## Прототип 0.1.0

При запуске мод заменяет `BS_SlimeGrowth` на `OS_BiomassGrowth` во всех определениях ксенотипов с этим геном, включая модовые. Другие гены, файлы мастерской и списки генов уже созданных пешек остаются на месте. У Pink Slime (Heal Slime) штатного гена роста нет, поэтому её механика сохраняется.

Новый ксенотип получает ещё и отдельный архоген поглощения. Сейчас доступны захват и переваривание добычи средствами Big and Small, обмен биомассы и интеграция с Fresh Meat. Переработка произвольных предметов и построек пока в планах. Проверяйте на отдельном сохранении.

## Сборка и проверка

Исходники в Git не содержат DLL. Установите .NET SDK 10 и выполните в корне проекта

```sh
dotnet run --project Tests -c Release
dotnet build Source -c Release
```

Сборка помещает DLL в `1.7/Assemblies`. Для сборки с локальной игрой укажите при сборке `-p:RimWorldDir="путь к папке с Assembly-CSharp.dll"`. Для сверки ксенотипов с установленным Big and Small – Slimes передайте тестам путь к его папке Defs после `--`.

Для установки скопируйте `About`, `1.7` и `LoadFolders.xml` в `RimWorld/Mods/OmnivorousSlime/`. Если используете готовый архив, распакуйте папку OmnivorousSlime в Mods.
