# All versions/checksums are pinned. Build-time network access is required; runtime is offline.

TINYCORE_VERSION="16.2"
TINYCORE_ISO_URL="http://tinycorelinux.net/16.x/x86_64/release/TinyCorePure64-${TINYCORE_VERSION}.iso"
TINYCORE_ISO_SHA256="774a47b91d1dc8a20fbd8b9b7570aaa3e770752a79f91220a6b85cc654e82ad6"
TINYCORE_ISO_MD5="439711f6339944989b690819ea299373"

DOTNET_RUNTIME_VERSION="8.0.34"
PUBLISH_RID="linux-x64"

QEMU_VERSION="11.1.0"
QEMU_SETUP_NAME="qemu-w64-setup-20260811.exe"
QEMU_SETUP_URL="https://qemu.weilnetz.de/w64/${QEMU_SETUP_NAME}"
QEMU_SETUP_SHA512="5bcf9eed634e8575a37b74f445af41a2fe4106da512d0c30c368301d4c105037fdfab40a5287367a28a957624cddebbc8c07e16c88ab6634f554cdf3d16bf543"
QEMU_SETUP_SHA256="f98a8aeb5f7faea9765b6dee28316c266cd179d80354a2fed8e50176f9a2e59f"

PYCDLIB_VERSION="1.14.0"
PYCDLIB_WHEEL="pycdlib-1.14.0-py2.py3-none-any.whl"
PYCDLIB_WHEEL_URL="https://files.pythonhosted.org/packages/0c/dd/95557c0e3bad0e8ba10c0f17d9deffb139b106eda528a744e544799cbbfb/${PYCDLIB_WHEEL}"
PYCDLIB_WHEEL_SHA256="a905827335f0066af3fd416c5cf9b1f29dffaf4d0914b714555213d1809f38d4"

LLAMA_VERSION="b12800"
LLAMA_ARCHIVE="llama-b12800-bin-ubuntu-x64.tar.gz"
LLAMA_URL="https://github.com/ggml-org/llama.cpp/releases/download/${LLAMA_VERSION}/${LLAMA_ARCHIVE}"
LLAMA_SHA256="5cdb713ff7ba383095308139e7a27ac2f68781e2999253c9ff343543d8fa4426"

MODEL_NAME="tinyllama-1.1b-chat-v1.0.Q4_K_M.gguf"
MODEL_URL="https://huggingface.co/TheBloke/TinyLlama-1.1B-Chat-v1.0-GGUF/resolve/main/${MODEL_NAME}"
MODEL_SHA256="9fecc3b3cd76bba89d504f29b616eedf7da85b96540e490ca5824d3f7d2776a0"
MODEL_SIZE="668788096"

DEB_BASE="https://deb.debian.org/debian/"
DEB_MANIFEST="config/debs.json"
