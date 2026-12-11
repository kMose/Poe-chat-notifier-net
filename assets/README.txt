# Bundled default notification sound: default_sound.wav
#
# Used as the fallback sound when a rule has no sound of its own and as the "Use default"
# target. build\build.ps1 copies this file into bin\ beside the executable.
#
# Source asset: a custom sound, replacing the generated two-tone chime.
# If this file is ever missing, the build regenerates the original chime via
# tools\make-default-sound.ps1 so the app never ships without a default sound.
#
# To use a different sound, replace default_sound.wav with any .wav (16-bit PCM recommended).
