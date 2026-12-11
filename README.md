# Proyecto Jarvis

Jarvis · Vale 0.4.6 para Windows. Asistente de comandos de voz local.

En **Ajustes**, activa «Iniciar en la bandeja al entrar a Windows con el micrófono activo» y guarda. En el siguiente inicio de sesión, Jarvis se abrirá en la bandeja y empezará a escuchar. Puedes pausar o reactivar el micrófono desde el icono V o con **Ctrl + Alt + V**. Al abrirlo manualmente desde su acceso directo, el micrófono comienza en pausa.

Las confirmaciones habladas usan **Microsoft Sabina Desktop, español de México (es-MX)** cuando está instalada y habilitada. En otro equipo, Jarvis usa una voz disponible de español de México, luego otra de español y finalmente la voz predeterminada de Windows. La opción «Confirmar acciones con la voz local de Windows» debe estar activada. Esta selección solo afecta a Jarvis.

El reconocimiento también prefiere **español de México (es-MX)**. Si el paquete mexicano está instalado como motor moderno de Windows (OneCore), Jarvis lo usa para reconocer los comandos y las aplicaciones del catálogo en este PC. No hace falta instalar español de España ni cambiar el idioma de Windows. En equipos sin reconocimiento mexicano, se conserva el motor clásico de español disponible. El idioma del motor elegido aparece al activar la escucha y en Actividad.

La escucha mexicana usa una conexión de escritorio independiente de la ventana. Con el micrófono activo, minimizar, cerrar la ventana o pulsar **Ir a la bandeja** mantiene la escucha. Puedes decir **«Vale, me escuchas»** o **«Vale, abre Jarvis»** desde otra aplicación. Pausar el micrófono o elegir **Salir de Jarvis** detiene la escucha.

Con el motor mexicano OneCore, los comandos del catálogo funcionan sin Internet. El dictado libre y las búsquedas con texto arbitrario se pueden escribir en Jarvis; por voz requieren un motor clásico compatible con dictado. Jarvis no activa servicios de dictado en línea. Los comandos deben empezar con «Vale» y superar el filtro de confianza.

Para comprobarlo, inicia Jarvis, activa el micrófono y di **«Vale, me escuchas»**. Debe responder con Sabina. Si no reconoce la voz, revisa el dispositivo de entrada, los permisos de micrófono de Windows y la sección **Actividad**. Si no responde en voz alta, revisa esa opción en Ajustes, el volumen y el dispositivo de salida de Windows.

Si Jarvis indica que Windows no ofrece reconocimiento local, abre las opciones de **Español (México)** en **Configuración > Hora e idioma** y comprueba **Reconocimiento de voz**. **Texto a voz** instala las voces de lectura, como Sabina. Mantén Español (México) en **Idiomas preferidos** para que la limpieza de Windows conserve el componente de reconocimiento.

El inicio automático usa `"ruta\Jarvis.exe" --tray --listen`. Si el micrófono aún no está listo, Jarvis hace hasta tres intentos, separados por cinco segundos. Pausar o salir cancela los reintentos. Al guardar Ajustes se actualizan también los registros de inicio de versiones anteriores que abrían Jarvis con el micrófono en pausa. Suspender, bloquear o apagar el equipo conservan sus controles actuales.

Para compilar y verificar:

```powershell
.\test.ps1
.\installer.ps1
.\package.ps1 -SkipBuild
```

El instalador se genera en `artifacts\Jarvis-Vale-Setup-0.4.6.exe` y el ejecutable en `dist\Jarvis.exe`. Si no tienes Inno Setup instalado, puedes indicar `-CompilerPath` a `installer.ps1`. Las pruebas comprueban el comando de inicio, la selección de voz, los comandos existentes y la interfaz; no reinician Windows, no emiten voz ni ejecutan acciones del PC.

`test-speech.ps1` verifica además el reconocimiento real de un WAV de Sabina con la gramática completa de es-MX y la ventana visible, minimizada y oculta. No usa el micrófono ni reproduce audio ni ejecuta comandos. La prueba de interfaz comprueba que los comandos recibidos desde la bandeja siguen llegando a Jarvis y que pausar la escucha los descarta. La comprobación final del dispositivo de entrada se hace hablando al micrófono con «Vale, me escuchas».

