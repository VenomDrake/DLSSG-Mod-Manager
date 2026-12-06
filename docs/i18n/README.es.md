# DLSSG Mod Manager

**Leer en:** [English](../../README.md) · [Italiano](README.it.md) · [简体中文](README.zh-Hans.md) · [हिन्दी](README.hi.md) · **Español** · [Français](README.fr.md) · [العربية](README.ar.md) · [বাংলা](README.bn.md) · [Português](README.pt.md) · [Русский](README.ru.md) · [اردو](README.ur.md)

**[Tutorial completo de uso: todos los botones, ajustes, comprobaciones y pasos de recuperación](USER_GUIDE.es.md)**

Una aplicación de escritorio para Windows que complementa [DLSSG for SM86](https://github.com/sdli1995/dlssg_for_sm86), [Apex Neural Rendering](https://github.com/apex-compute/ANR) y [OptiScaler](https://github.com/optiscaler/OptiScaler): comprueba el PC y el juego, instala un paquete verificado del mod y conserva un historial de cambios que permite recuperar el estado anterior.

## Créditos

- **Mod original:** [DLSSG for SM86](https://github.com/sdli1995/dlssg_for_sm86), de [sdli1995](https://github.com/sdli1995) y los colaboradores del proyecto.
- **Adaptación para RTX 20 / SM75:** [Coldwood1026](https://github.com/Coldwood1026), reconocido en los [avisos del proyecto original](https://github.com/sdli1995/dlssg_for_sm86/blob/main/THIRD_PARTY_NOTICES.txt).
- [OptiPatcher](https://github.com/optiscaler/OptiPatcher), de sus colaboradores, tiene **licencia MIT**. Su licencia original se conserva junto al complemento opcional.
- **Este gestor:** una interfaz independiente de instalación y diagnóstico. El mérito del mod original corresponde a sus autores; el gestor no se atribuye su trabajo ni afirma tener su aprobación oficial.

## Gestor estable 0.8.2

[Descarga la versión estable v0.8.2](https://github.com/VenomDrake/DLSSG-Mod-Manager/releases/tag/v0.8.2): [ZIP portátil](https://github.com/VenomDrake/DLSSG-Mod-Manager/releases/download/v0.8.2/DLSSGModManager-Portable-win-x64.zip) · [instalador de Windows](https://github.com/VenomDrake/DLSSG-Mod-Manager/releases/download/v0.8.2/DLSSGModManager-Setup.msi). El gestor es una versión estable. **ANR sigue siendo la beta FG-V.B17 del proyecto original**; la etiqueta Beta se refiere a esa tecnología, no a esta versión del gestor.

La versión **0.5.1** añade OptiScaler independiente junto a SM86 y ANR.

La versión **0.5.2** añade un **Tutorial** interactivo integrado y disponible sin conexión, con búsqueda, un recorrido de ocho pasos para la primera instalación, **?** junto a cada ajuste y ayuda contextual con **F1**.

La versión **0.6.0** añade **ajustes avanzados FSR / XeSS y de imagen** revisados, además de **OptiPatcher como complemento de compatibilidad opcional** para OptiScaler independiente. Las elecciones existentes no cambian hasta que apliques los ajustes; ningún complemento se activa automáticamente.

**0.7.0** · Tras elegir un juego, **Aconséjame** te sugiere una tecnología según tu GPU y tu objetivo. Las comprobaciones que bloquean la instalación explican cómo proceder.

**0.8.0** · Verifica los archivos del mod, repara los que faltan o vuelve a una copia anterior. Antes de confirmar una reparación o restauración, puedes ver qué pasará con cada archivo.

**0.8.1** · El gestor comprueba automáticamente los nuevos paquetes de SM86, incluida la versión 0.4.3. Si una actualización requiere revisión, puedes seguir iniciando el juego, comprobar la instalación y consultar tus copias de seguridad. Si hay un paquete compatible, el gestor indica qué versión puedes aplicar.

### Requisitos de SM86 y ANR

- Elige **Reescalado y generación de fotogramas**: SM86 original (NVIDIA DLSS-G / XeSS-FG) o **Apex Neural Rendering · Beta**. El gestor admite ANR en **NVIDIA GTX 16 / RTX 20–50** y **AMD Radeon RX 5000/6000/7000/9000**; **GTX 10 / Pascal no es compatible**. El juego debe ofrecer DLSS Frame Generation nativo mediante **Direct3D 12 o Vulkan**.
- Este gestor admite ANR solo en **Windows 10/11 x64**; **Linux, Steam Deck e Intel Arc quedan fuera del alcance compatible de esta versión**. La compatibilidad con AMD se comprobó mediante pruebas automáticas, sin una prueba en el juego con hardware AMD. Confirma la generación real en el registro del juego.
- El gestor elige **Full** si el juego no tiene OptiScaler o **Addon** para una instalación OptiScaler compatible. Descarga los paquetes directamente de la versión oficial y verifica SHA-256; los binarios y modelos ANR y OptiScaler **no se incluyen con el gestor**. La receta ANR revisada es **FG-V.B17**; las futuras recetas desconocidas quedan bloqueadas. El gestor comprueba el repositorio oficial de ANR al iniciar si ANR está seleccionado y cada vez que eliges ANR. Descarga automáticamente una versión nueva o indica que la versión en caché ya es la última. Cada juego se actualiza solo al pulsar la acción de actualización, tras las comprobaciones y la copia de seguridad.
- Cierra el juego antes de instalar o cambiar. El gestor verifica conflictos, registra los archivos gestionados y crea copias recuperables antes de modificar. El cambio de proveedor, la desactivación y la restauración comparten diario e historial; los archivos desconocidos o modificados externamente están protegidos. Addon conserva el cargador OptiScaler existente. Usa **Restaurar estado anterior** para deshacer el cambio.
- Empieza sin conexión a **2×**. ANR tiene ajustes propios de ruta de cálculo, luminancia HDR y cambios de escena, y su propio registro; las opciones exclusivas de SM86 no se aplican. Los multiplicadores dependen del juego. La confirmación del registro es una prueba inicial, no garantiza estabilidad prolongada. No uses ningún proveedor en juegos online protegidos por anti-cheat.

Activa **NVIDIA DLSS Frame Generation** en el juego. El selector **2×** gris o bloqueado puede ser normal si es el único multiplicador disponible; no demuestra que la generación esté activa. Juega brevemente y lee el registro en **Diagnóstico**. Para ANR, comprueba las evaluaciones de generación correctas y los errores, no solo “ANR cargado”. Un registro parcial o demasiado grande no permite confirmar toda la sesión. Si sigue pendiente, cierra el juego y vuelve a leer el registro.

**Créditos ANR:** [Apex Compute / Apex Neural Rendering](https://github.com/apex-compute/ANR); [OptiScaler](https://github.com/optiscaler/OptiScaler) y sus colaboradores. OptiScaler usa GPL-3.0; código, binarios y modelos ANR siguen sujetos a los términos de sus autores. El gestor no cambia sus licencias. Consulta la [pregunta sobre la licencia](https://github.com/apex-compute/ANR/issues/9).

## OptiScaler independiente

**El gestor estable 0.8.2 incluye la integración independiente de OptiScaler.**

[Descargar versión estable v0.8.2](https://github.com/VenomDrake/DLSSG-Mod-Manager/releases/tag/v0.8.2): [ZIP](https://github.com/VenomDrake/DLSSG-Mod-Manager/releases/download/v0.8.2/DLSSGModManager-Portable-win-x64.zip) · [MSI](https://github.com/VenomDrake/DLSSG-Mod-Manager/releases/download/v0.8.2/DLSSGModManager-Setup.msi).

El gestor 0.4.3 y posteriores comprueban automáticamente las actualizaciones y muestran un aviso; descargar e instalar la actualización del gestor exige tu consentimiento. La versión 0.4.2 y anteriores pueden necesitar una actualización manual inicial por el cambio de nombre del repositorio. Actualizar el gestor no modifica las mods de los juegos.

La instalación y la recuperación se comprobaron mediante pruebas automáticas. Todavía no hemos validado OptiScaler independiente en una partida real; comprueba el motor y la calidad visual en tu juego.

Elige **OptiScaler · Reescalado / FG** para integrar [OptiScaler oficial](https://github.com/optiscaler/OptiScaler). **Este gestor no es una aplicación oficial de OptiScaler.** El paquete revisado es el estable **v0.9.5**; la rama v10 nightly/master y el cargador incluido en ANR usan procedimientos distintos.

- Al iniciar y al seleccionarlo, el gestor comprueba la versión estable oficial, descarga el paquete completo y verifica SHA-256 e inventario. Las futuras versiones no revisadas pueden descargarse, pero su instalación queda bloqueada. No se ejecutan scripts de instalación ni se incluyen los binarios originales en el gestor.
- Selecciona el ejecutable de renderizado x64 real. OptiScaler necesita una entrada DLSS, FSR o XeSS compatible; el reescalado no exige DLSS Frame Generation nativo. Algunas integraciones FSR internas no pueden identificarse por archivos: un resultado inconcluso solicita revisión, sin declarar el juego incompatible. Los requisitos dependen del motor, API, GPU y controlador; detectar NVIDIA, AMD o Intel no garantiza todas las salidas.
- Empieza con **reescalado automático y generación desactivada**. Hay ajustes separados para DirectX 11, DirectX 12 y Vulkan, entrada/salida FG, identidad GPU en DXGI y diagnóstico. Pulsa **Insert** en el juego para todos los ajustes y el motor activo. DLSS exige NVIDIA RTX; FG tiene requisitos adicionales. FSR 4 no se fuerza en hardware incompatible.
- Instalar, actualizar o cambiar entre SM86, ANR y OptiScaler exige cerrar el juego y conserva un historial de copias verificadas. Los cargadores ajenos, binarios modificados y archivos desconocidos están protegidos; las instalaciones manuales no se adoptan silenciosamente. Un addon ANR externo puede exigir restaurar antes su instalación externa. Actualizar la caché no modifica juegos automáticamente.

El registro OptiScaler acredita carga diagnóstica, **no fotogramas generados ni mejoras de rendimiento**. Comprueba el motor activo, las estadísticas y la calidad dentro del juego. Usa mods solo en **juegos de un jugador sin conexión**; el anti-cheat puede causar expulsiones permanentes.

![Ajustes de OptiScaler](../settings-optiscaler.png)

Los controles avanzados FSR/XeSS incluyen actualización, modelo y preajuste interno FSR4, pipelines y memoria XeSS, nitidez CAS/DA, anulación de nitidez y corrección HUD OptiFG. Los valores iniciales siguen en Auto; los modelos manuales y la corrección HUD tienen comprobaciones adicionales. OptiPatcher es opcional e independiente, se descarga del proyecto original y solo se instala tras revisión, confirmación y copia de seguridad. Un EXE reconocido es un candidato, no una garantía de funcionamiento.

**OptiPatcher es un complemento opcional, no otro proveedor.** Requiere OptiScaler independiente y un nombre exacto de EXE de renderizado revisado. La coincidencia del nombre **no** demuestra que los patrones del parche correspondan a la versión actual del juego: el aviso permanece y debes probar sin conexión. El paquete revisado **v0.42** y la **compilación rolling del 2026-11-29**, revisada por separado, tienen identidades y listas de juegos distintas. El gestor verifica el paquete oficial y su SHA-256 fijado; una descarga posterior sin revisar sigue bloqueada. Mantén la suplantación de GPU en **Auto o Desactivada**. Los juegos exclusivamente en línea o protegidos por anti-cheat siguen siendo inadecuados.

![OptiPatcher · complemento de compatibilidad opcional](../settings-optipatcher.png)



![Verificar instalación](../maintenance.png)

![Vista previa de la aplicación](../screenshot.png)

![Ajustes del mod ANR](../settings-anr.png)

![Tutorial interactivo y recorrido guiado](../tutorial.png)

## Funciones

- Organiza la gestión de juegos, los ajustes del mod, el diagnóstico y el tutorial interactivo en cuatro páginas claras, conservando el fondo azul oscuro y los detalles originales en verde menta.
- Al iniciarse, comprueba el **paquete completo de la última versión oficial**, antes de analizar el hardware y el juego. Descarga automáticamente un paquete nuevo e indica cuándo la caché verificada ya está actualizada.
- Compara el ID de la versión, el ID del archivo y SHA-256, detectando también archivos reemplazados sin cambiar el número de versión. El estado sin conexión se distingue de “última versión”.
- Comprueba Windows x64, la arquitectura GPU y los controladores según la tecnología elegida: solo NVIDIA para SM86, GPU NVIDIA o AMD compatibles para ANR. SM86 requiere programación de GPU acelerada por hardware (HAGS); solo se confirma su activación mediante el registro del runtime del juego. El proyecto ANR no especifica un requisito de HAGS.
- Acepta una carpeta de juego o su EXE de renderizado y descubre los juegos instalados en las bibliotecas de Steam. Encuentra los ejecutables de renderizado de Unreal y permite resolver selecciones ambiguas.
- Examina la arquitectura x64, la generación del runtime DLSS-G nativo, indicios de DirectX 12 / Vulkan, indicadores conocidos de anti-cheat, cargadores existentes, procesos del juego y espacio disponible. La presencia de archivos no certifica que un juego vaya a funcionar.
- **SM86:** Muestra el motor, multiplicador, optimización, preajuste, sustitución de SR, ajustes de flujo/HUD de XeSS, cargador y opciones de registro. **Los valores recomendados son DLSS, 2×, optimización con salida exacta y sustitución de SR desactivada (Off).**
- Solo instala o actualiza después de revisar y confirmar. Prepara los archivos verificados, guarda una copia del estado anterior, desactiva los cargadores antiguos antes de modificar los archivos del runtime y activa el nuevo cargador al final.
- Permite desactivar y restaurar, protege los archivos modificados fuera del gestor y registra un diario de recuperación para cambios interrumpidos. Conserva las copias de seguridad, incluidos los archivos adicionales desplazados.
- **SM86:** Lee la última sesión de juego registrada. Para confirmar la generación real de fotogramas exige la creación correcta de la función NGX 11 y su primera evaluación.
- El diagnóstico de ANR distingue la carga de la generación real y muestra los recuentos de evaluaciones y errores de generación de una sesión registrada completa.
- Exporta un informe de diagnóstico local con las rutas del usuario y del juego ocultas. No requiere cuentas ni recopila telemetría.

## Cómo orientarse

- **Gestión de juegos:** elige un juego, consulta el resultado de compatibilidad y usa la acción principal de instalación o actualización de la parte inferior.
- **Ajustes del mod:** consulta todas las opciones disponibles, con los valores recomendados ya seleccionados.
- **Diagnóstico:** revisa todas las comprobaciones y el registro del juego, exporta un informe, desactiva el mod o restaura el estado anterior.
- **Tutorial:** consulta la guía completa sin conexión, busca ajustes, inicia el recorrido guiado de ocho pasos o usa **? / F1** para obtener explicaciones contextuales.

## Descarga y uso

[Descarga la versión estable v0.8.2](https://github.com/VenomDrake/DLSSG-Mod-Manager/releases/tag/v0.8.2): [ZIP portátil](https://github.com/VenomDrake/DLSSG-Mod-Manager/releases/download/v0.8.2/DLSSGModManager-Portable-win-x64.zip) · [instalador de Windows](https://github.com/VenomDrake/DLSSG-Mod-Manager/releases/download/v0.8.2/DLSSGModManager-Setup.msi).

Utiliza `DLSSGModManager.exe` del paquete portátil o ejecuta `DLSSGModManager-Setup.msi`, que instala el programa para el usuario actual. Los binarios publicados no requieren instalar por separado .NET, Python ni CUDA Toolkit.

> **Juegos en línea: riesgo de expulsión**
>
> Usar este mod modifica los archivos del juego. Recomendamos encarecidamente usarlo solo en juegos sin conexión para un jugador. Los sistemas antitrampas o las reglas del juego pueden considerarlo una modificación no autorizada y sancionarte con una expulsión. No se proporciona ningún método de evasión ni protección contra expulsiones.

1. Abre el gestor y deja que compruebe o descargue el paquete oficial del mod.
2. En **Gestión de juegos**, elige un juego de Steam, una carpeta de juego o su EXE de renderizado.
3. Lee el panel de resultados y abre **Diagnóstico** para ver todas las comprobaciones. Un anti-cheat detectado, un runtime no compatible, un cargador desconocido en conflicto o el juego en ejecución impiden la instalación.
4. Revisa todas las opciones en **Ajustes del mod**. Para **SM86/ANR**, empieza con **2×**; para **OptiScaler**, usa **reescalado Auto y entrada/salida FG desactivadas (Off/Off)**. Elige **Instalar mod** o **Actualizar mod** en la barra de acciones inferior y confirma el destino.
5. Inicia el juego. Con **SM86/ANR**, activa **DLSS Frame Generation** en sus ajustes gráficos; algunos juegos requieren reiniciarse. Con **OptiScaler**, activa un **reescalador temporal compatible** y pulsa **Insert** para comprobar la salida activa; no hace falta activar DLSS FG para esta primera prueba de reescalado.
6. En **Diagnóstico**, elige **Leer registro del juego**. Para **SM86/ANR**, comprueba si se creó la función y si la generación comenzó realmente. Para **OptiScaler**, el registro indica la carga y los errores; confirma la salida activa y el resultado visual en la superposición **Insert**.

El gestor no modifica HAGS ni los controladores automáticamente. Abre los ajustes gráficos de Windows y la página adecuada de controladores NVIDIA o AMD. Para SM86, activa HAGS y reinicia Windows; después confirma su activación en el registro del juego. El proyecto ANR no especifica un requisito de HAGS.

## Actualizar el gestor

El gestor comprueba silenciosamente sus propias versiones de GitHub en segundo plano. Solo aparece un pequeño aviso cuando hay una versión estable más reciente del gestor; se omiten los borradores y las versiones preliminares.

**El repositorio ahora se llama [VenomDrake/DLSSG-Mod-Manager](https://github.com/VenomDrake/DLSSG-Mod-Manager).** Si el gestor **0.4.2 o anterior** deja de detectar actualizaciones tras el traslado, instala **0.4.3 o posterior** una vez con el MSI más reciente o sustituye el paquete portátil completo con el gestor cerrado. Se conservan los juegos y las copias de seguridad; las siguientes actualizaciones usan el nuevo repositorio.

Elige **Actualizar y reiniciar** cuando te convenga, tras finalizar la operación actual. El gestor selecciona automáticamente el ZIP portable o el MSI adecuado para la instalación actual, lo descarga, verifica su SHA-256 con el resumen del archivo de la versión oficial de GitHub, se cierra, instala la actualización y vuelve a abrirse. Se conservan los juegos, los ajustes y las copias de seguridad. Las próximas actualizaciones no requieren visitar GitHub ni sustituir archivos manualmente.

**El paso de 0.1.0 a 0.2.0 requiere una única actualización manual**, porque 0.1.0 no incluye el actualizador. Cierra 0.1.0 y ejecuta el nuevo MSI o extrae el nuevo paquete portable completo en la carpeta de tu aplicación portable, usando el mismo tipo de paquete que antes. A partir de 0.2.0, las siguientes actualizaciones del gestor se pueden instalar desde la aplicación.

**Corrección única para las instalaciones MSI 0.2.0/0.2.1:** su actualización MSI desde la aplicación puede fallar con el error **1639** de Windows Installer o mostrar su ventana de ayuda. Cierra el gestor, descarga y ejecuta **una vez el MSI más reciente (0.2.2 o posterior)** de la versión indicada arriba y conserva la misma carpeta de instalación. Instalar el MSI 0.2.1 no corrige este fallo. Tras instalar 0.2.2, las siguientes actualizaciones desde la aplicación utilizan el actualizador corregido. Las instalaciones portátiles no se ven afectadas por este problema de MSI.

Las actualizaciones del gestor y de los mods son independientes. Actualizar el gestor no cambia ninguna instalación en los juegos. Los procedimientos revisados son **SM86 0.4.1 / 0.4.2 / 0.4.3** y **ANR FG-V.B15 / FG-V.B17**.

## Compatibilidad y limitaciones

El gestor funciona en **Windows 10/11 x64**. **SM86** está destinado a las GPU **RTX 20/30** compatibles; el procedimiento revisado corresponde al mod **0.4.1 / 0.4.2 / 0.4.3**, con controlador **R580 o posterior** y runtime **310.9.16**. **ANR** admite **NVIDIA GTX 16 / RTX 20–50** y **AMD Radeon RX 5000/6000/7000/9000**, requiere DLSS Frame Generation nativo mediante **Direct3D 12 o Vulkan** y usa el procedimiento revisado **FG-V.B17**. **GTX 10 / Pascal no es compatible.** Descargar una versión nueva del proyecto original no aprueba sus requisitos: los procedimientos desconocidos siguen bloqueados hasta que se actualice el gestor.

**SM86:** El juego debe incluir DLSS Frame Generation nativo y ejecutarse con DirectX 12. El procedimiento actual admite runtimes 310.x; las generaciones antiguas se rechazan. Un multiplicador más alto depende de la integración del juego. XeSS está limitado a 4×; DLSS 6× requiere una integración que lo admita.

En SM86 0.4.2, `[XeSSFG] UseHudless=Auto` se comporta como `0`: se interpola toda la imagen, incluida la interfaz.

Los indicadores conocidos de anti-cheat bloquean la instalación. Su ausencia no demuestra que un juego carezca de anti-cheat. No utilices mods inyectados en juegos en línea protegidos por anti-cheat.

**SM86:** Las instalaciones manuales existentes que coincidan con la versión verificada actual pueden incorporarse a la gestión tras comprobar los hashes de sus DLL. Un mod manual antiguo o desconocido sin un registro del gestor se trata como un conflicto en lugar de sobrescribirse. Las instalaciones realizadas posteriormente por el gestor pueden actualizarse y restaurarse mediante su inventario y sus copias de seguridad. **ANR:** Una instalación manual de ANR no gestionada se trata como un conflicto.

La primera verificación en un registro es una prueba inicial, no una garantía de estabilidad en sesiones largas ni de duplicar los FPS renderizados. Los fotogramas generados que se muestran y la latencia de entrada son medidas diferentes.

El gestor y el MSI no están firmados en esta compilación. No se importa ningún certificado de firma. El paquete original 0.4.1 utiliza un certificado de prueba autofirmado cuyo nombre difiere del indicado en su README; la procedencia del paquete se verifica mediante el resumen criptográfico del archivo de GitHub, no mediante la confianza de Windows en el editor.

## Idiomas

El inglés es el idioma de origen; también están disponibles italiano, chino simplificado, hindi, español, francés, árabe, bengalí, portugués, ruso y urdu. La aplicación sigue un idioma de interfaz de Windows compatible y permite cambiarlo. El árabe y el urdu usan una disposición de derecha a izquierda. Los 11 archivos de recursos tienen las mismas claves; se agradece la revisión comunitaria de las traducciones. Los valores de configuración avanzados y los detalles de las excepciones de diagnóstico pueden conservar sus nombres técnicos originales.

## Datos locales y recuperación

- Caché verificada de paquetes y preferencia de idioma: `%LOCALAPPDATA%\DLSSGModManager`.
- Inventario del juego: `.dlssg-manager.json` junto al EXE de renderizado.
- Copias de seguridad: `.dlssg-manager-backups` junto a ese EXE. Conserva esta carpeta para mantener el historial de restauración.
- El archivo `.dlssg-manager.transaction.json` señala una operación interrumpida; la siguiente instalación, restauración o desactivación la recupera antes de continuar y requiere que el juego esté cerrado.

[Instalación y copias de seguridad](USER_GUIDE.es.md#backup) · Abre **Historial de copias de seguridad** y selecciona un punto disponible por su fecha, operación y versión. Abre **Vista previa de los cambios** y revisa qué archivos se añadirán, sustituirán o eliminarán. Confirma si la lista coincide con lo que quieres deshacer. Volver al punto anterior a la primera instalación gestionada puede eliminar el mod.

Desinstalar el gestor desde Windows elimina la aplicación, no los mods instalados en los juegos. Restaura los juegos afectados antes de desinstalarlo si también quieres quitar esos mods. Las copias de seguridad de los juegos y la caché descargada se conservan.

## Compilación y pruebas

Instala el SDK de .NET 10 en Windows x64 y ejecuta:

```powershell
.\scripts\test.ps1
.\scripts\build.ps1
```

El script de compilación publica una aplicación autónoma de un solo archivo, un ZIP portátil, un MSI y sumas de comprobación SHA-256 en `artifacts`. Si es necesario, WiX 4.0.6 se instala como herramienta de compilación en `tools`. La salida no incluye DLL descargadas del mod.

Las pruebas utilizan paquetes sintéticos y una DLL de prueba x64 inocua con metadatos de versión. No requieren juegos, hardware NVIDIA o AMD ni conexión de red. Hay una prueba opcional de la versión en línea con `dotnet run --project tests/ReleaseTests -- --live`.

Para abrir una vista previa de la interfaz en modo de solo lectura sobre un juego local:

```powershell
dotnet run --project src/DlssgManager.Desktop -- --read-only --game 'D:\Games\Example'
```

`--data-dir <path>` aísla la caché y las preferencias del gestor para las pruebas. `--read-only` desactiva los cambios en los archivos del juego.

## Publicar tu fork

Crea un repositorio público de GitHub y sube este árbol de código fuente. El flujo de trabajo de Windows incluido compila y prueba las pull requests y los envíos a la rama principal. Una etiqueta como `v0.8.2` también publica los binarios como una versión de GitHub mediante el token de Actions del repositorio. No se guarda ningún token en el código fuente ni se exige a los usuarios finales.

Consulta [CONTRIBUTING.md](../../CONTRIBUTING.md), [SECURITY.md](../../SECURITY.md) y [THIRD_PARTY_NOTICES.md](../../THIRD_PARTY_NOTICES.md). Este gestor independiente tiene licencia MIT; el material del mod original mantiene sus propias condiciones.
