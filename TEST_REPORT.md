# Гран-при r8 — локальные проверки

Проверены на изолированных копиях: сохранение и восстановление двух банков, возврат после блокировки и прерывания, проверка автономной установки, отказ от неподписанных данных и откат локального текста. Тестовый HTTP-сервер разорвал соединение после 171 719 байт; повторный запрос получил оставшиеся 1 115 325 байт с кодом 206. Проверка позиции WinMM выполнена на беззвучном буфере. Игра не запускалась, реальная папка F1 25 не менялась. Подписанные тестовые данные не публикуются.

# Проверки обновления 0.33.2

Диагностика: 43 проверки ядра, 46 интеграционных UI, 59 голосовых модулей и 19 текстового транспорта — всего 167. Нативный интерфейс: 205 проверок. Общий CI дополнительно проверяет совместимость, целостность, установку/восстановление, упаковку EXE, геометрию окон и сохранение оригиналов.

Тесты используют искусственные папки; установленная игра не запускается и не изменяется. Изображения новых окон проверены. Проверка всех реплик непосредственно в игре и независимая антивирусная оценка не заявляются.

Ниже — исторические отчёты предыдущих версий.

# Additional launcher checks

UI_TEST_PASS checks=187 real_game_writes=false
SPEECH_UI_PASS checks=48 host_calls=0 game_writes=false registry_writes=false
MAX_VOICE_UI_PASS checks=36 host_calls=0 game_writes=false registry_writes=false

- Baseline reproduces startup-language mismatch, keyboard targets behind dialogs and hidden path error.
- Corrected state audit:80 checks,0 findings.
- Single-EXE launch-directory hint tested separately from compatibility, and end-to-end in the wrapper.
- Engine, text, fonts, compatibility profiles and voice hosts unchanged.
- No game launch, real game/registry writes, or screenshot-capture workaround.
