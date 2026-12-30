# Omnivorous Slime · RimWorld 1.7

Всеядная слизь — новый ксенотип для Big and Small. Проект в разработке. [План механик](docs/Design.ru.md).

## Зависимости

Нужны RimWorld 1.7, Biotech, [Harmony](https://steamcommunity.com/sharedfiles/filedetails/?id=2009463077) и три мода RedMattis.

1. [Big and Small – Framework](https://steamcommunity.com/sharedfiles/filedetails/?id=2925432336)
2. [Big and Small – Genes & More](https://steamcommunity.com/sharedfiles/filedetails/?id=2920751126)
3. [Big and Small – Slimes](https://steamcommunity.com/sharedfiles/filedetails/?id=3027202907)

Загрузите Omnivorous Slime после них. [Divine Bio](https://steamcommunity.com/sharedfiles/filedetails/?id=3853237872) нужен только для взаимодействия с роем. Игра и сторонние моды устанавливаются отдельно.

## Тестовая сборка 0.2.0

<img src="1.7/Textures/OmnivorousSlime/Omnivore.png" width="72" alt="Всеядная слизь"> <img src="1.7/Textures/OmnivorousSlime/Growth.png" width="58" alt="Рост"> <img src="1.7/Textures/OmnivorousSlime/Absorption.png" width="58" alt="Поглощение"> <img src="1.7/Textures/OmnivorousSlime/Assimilation.png" width="58" alt="Ассимиляция"> <img src="1.7/Textures/OmnivorousSlime/Corrosion.png" width="58" alt="Поедатель построек">

Для первого запуска создайте новую пешку «Всеядная слизь» на отдельном сохранении. В её геном входят рост за счёт биомассы, поглощение, архитовая ассимиляция и поедатель построек. Итоговый метаболизм −3.

1. Выберите слизь и откройте **Переработчик** рядом со «Здоровьем» или на панели действий.
2. Нажмите «Поглотить» и выберите предмет. Можно нажать ПКМ по предмету на карте. Слизь должна подойти к цели. Стопка подбирается в пределах вместимости. Наркотики берутся по одной дозе.
3. Для живой добычи призовите пешку на службу. Для построек нажмите ПКМ → «Присосаться». Разъедание навсегда снижает максимум прочности.
4. Отдельные кнопки выплёвывают одну стопку или выпускают одну живую цель. При угрозе взрыва первыми выходят предметы с ближайшим срабатыванием.

При запуске мод заменяет `BS_SlimeGrowth` на `OS_BiomassGrowth` во всех определениях ксенотипов с этим геном, включая модовые. У Pink Slime (Heal Slime) штатного гена роста нет, поэтому её механика сохраняется. Мод не обновляет гены уже существующих пешек.

[Механика, ограничения и проверка в игре](docs/Design.ru.md)

## Сборка и проверка

Исходники в Git не содержат DLL. Установите .NET SDK 10 и выполните в корне проекта

```sh
dotnet run --project Tests -c Release
dotnet build Source -c Release
```

Сборка помещает DLL в `1.7/Assemblies`. Для сборки с локальной игрой укажите при сборке `-p:RimWorldDir="путь к папке с Assembly-CSharp.dll"`. Для сверки ксенотипов с установленным Big and Small – Slimes передайте тестам путь к его папке Defs после `--`.

Для установки скопируйте `About`, `1.7` и `LoadFolders.xml` в `RimWorld/Mods/OmnivorousSlime/`. Если используете готовый архив, распакуйте папку OmnivorousSlime в Mods.
