# 文档组件原始资源与许可核对

QuickGloss 2.0.0-beta3 的可选运行环境面向 Windows x64。构建脚本核对的是此版本固定的下载内容。表中许可简称用于导航，具体权利义务以原包、各文件附带的声明和上游条款为准。所有文件的源地址、候选镜像、字节数和 SHA-256 见 [Babel.lock.json](Babel.lock.json)。

## 主要来源与边界

- [BabelDOC 0.8.2](https://github.com/funstory-ai/BabelDOC/releases/tag/v0.8.2) 与 [AGPL 3.0 许可](https://github.com/funstory-ai/BabelDOC/blob/main/LICENSE)。独立的 pdf_stdio.py 以 AGPL-3.0-only 提供可编辑源文件和许可证。运行时通过本地标准流交换文本。进程边界本身不能代替法律判断。
- [PyMuPDF 和 MuPDF](https://pymupdf.readthedocs.io/en/latest/about.html#license-and-copyright) 提供 AGPL 及 Artifex 商业授权。此交付未购买或声明拥有商业授权。若另行分发运行环境，应先满足相应授权、源代码提供、声明及与其他许可的兼容要求。
- [CPython 3.12.10 Windows embeddable x64](https://www.python.org/downloads/release/python-31210/) 保留 LICENSE.txt 和第三方声明。依赖包直接从发行方下载，原样解压，保留 dist-info 与其中的许可文件。原始发布包的上游项目地址可通过下表的 PyPI 版本页面查询。
- DocLayout-YOLO DocStructBench 的 [ONNX 发布页](https://huggingface.co/wybxc/DocLayout-YOLO-DocStructBench-onnx) 和 [基础权重页](https://huggingface.co/juliozhao/DocLayout-YOLO-DocStructBench) 均标注 Apache-2.0。[上游训练代码仓库](https://github.com/opendatalab/DocLayout-YOLO) 标注 AGPL-3.0。客户端下载指定 ONNX 文件，不随主包重发训练代码或权重，单独分发权重前应核实转换来源和授权链。
- [BabelDOC-Assets](https://github.com/funstory-ai/BabelDOC-Assets) 提供字体及 CMap 的处理结果。CMap 需保留 [Adobe 原许可和版权声明](https://github.com/adobe-type-tools/cmap-resources/blob/master/LICENSE.md)。字体逐个读取内部名称表的许可记录，可查看 [SIL OFL 1.1](https://openfontlicense.org/)。再分发须保留字体声明，遵守保留名称要求及不得单独售卖等限制。
- [tiktoken 代码](https://github.com/openai/tiktoken/blob/main/LICENSE) 使用 MIT，编码表从 [OpenAI 原始地址](https://openaipublic.blob.core.windows.net/encodings/o200k_base.tiktoken) 获取。单独再分发编码表的条款未独立确认。不要据代码许可推定所有数据可自由再分发。

## Python 包

| 来源与版本 | 主要许可或声明 | 原包内可核对的文件 |
|---|---|---|
| [annotated-types 0.8.0](https://pypi.org/project/annotated-types/0.8.0/) | MIT | LICENSE |
| [anyio 4.16.0](https://pypi.org/project/anyio/4.16.0/) | MIT | LICENSE |
| [BabelDOC 0.8.2](https://pypi.org/project/BabelDOC/0.8.2/) | AGPL-3.0 | LICENSE |
| [certifi 2026.11.20](https://pypi.org/project/certifi/2026.11.20/) | MPL-2.0 | LICENSE |
| [cffi 2.1.1](https://pypi.org/project/cffi/2.1.1/) | MIT-0 | LICENSE |
| [chardet 7.7.0](https://pypi.org/project/chardet/7.7.0/) | 0BSD | LICENSE |
| [charset-normalizer 3.5.3](https://pypi.org/project/charset-normalizer/3.5.3/) | MIT | LICENSE |
| [cloudpickle 3.1.3](https://pypi.org/project/cloudpickle/3.1.3/) | BSD-3-Clause | LICENSE |
| [colorama 0.4.6](https://pypi.org/project/colorama/0.4.6/) | BSD-3-Clause | LICENSE.txt |
| [ConfigArgParse 1.10.2](https://pypi.org/project/ConfigArgParse/1.10.2/) | MIT | LICENSE |
| [cryptography 51.0.1](https://pypi.org/project/cryptography/51.0.1/) | Apache-2.0 OR BSD-3-Clause | LICENSE, LICENSE.APACHE, LICENSE.BSD |
| [flatbuffers 26.12.11](https://pypi.org/project/flatbuffers/26.12.11/) | Apache 2.0 | LICENSE |
| [freetype-py 2.5.1](https://pypi.org/project/freetype-py/2.5.1/) | BSD-3-Clause + FreeType notice | LICENSE.txt |
| [h11 0.16.0](https://pypi.org/project/h11/0.16.0/) | MIT | LICENSE.txt |
| [httpcore 1.0.9](https://pypi.org/project/httpcore/1.0.9/) | BSD-3-Clause | LICENSE.md |
| [httpcore2 2.18.1](https://pypi.org/project/httpcore2/2.18.1/) | BSD-3-Clause | LICENSE.md |
| [httpx 0.29.0](https://pypi.org/project/httpx/0.29.0/) | BSD-3-Clause | LICENSE.md |
| [httpx2 2.18.1](https://pypi.org/project/httpx2/2.18.1/) | BSD-3-Clause | LICENSE.md |
| [hyperscan 0.9.1](https://pypi.org/project/hyperscan/0.9.1/) | MIT | LICENSE |
| [idna 3.22](https://pypi.org/project/idna/3.22/) | BSD-3-Clause | LICENSE.md |
| [ImageIO 2.39.0](https://pypi.org/project/ImageIO/2.39.0/) | BSD-2-Clause | LICENSE |
| [jiter 0.21.0](https://pypi.org/project/jiter/0.21.0/) | MIT | LICENSE |
| [joblib 1.6.0](https://pypi.org/project/joblib/1.6.0/) | BSD-3-Clause | LICENSE.txt |
| [lazy-loader 0.6](https://pypi.org/project/lazy-loader/0.6/) | BSD-3-Clause | LICENSE.md |
| [markdown-it-py 4.4.0](https://pypi.org/project/markdown-it-py/4.4.0/) | MIT | LICENSE, LICENSE.markdown-it |
| [mdurl 0.1.2](https://pypi.org/project/mdurl/0.1.2/) | MIT | LICENSE |
| [ml_dtypes 0.7.0](https://pypi.org/project/ml_dtypes/0.7.0/) | Apache-2.0 | LICENSE, LICENSE.eigen |
| [msgpack 1.2.4](https://pypi.org/project/msgpack/1.2.4/) | Apache-2.0 | COPYING |
| [narwhals 2.31.0](https://pypi.org/project/narwhals/2.31.0/) | MIT | LICENSE.md |
| [networkx 3.7](https://pypi.org/project/networkx/3.7/) | BSD-3-Clause | LICENSE.txt |
| [numpy 2.5.5](https://pypi.org/project/numpy/2.5.5/) | BSD-3-Clause + bundled libraries | LICENSE.txt, LICENSE.md, LICENSE, COPYING, dragon4_LICENSE.txt |
| [onnx 1.24.0](https://pypi.org/project/onnx/1.24.0/) | Apache-2.0 | LICENSE, NOTICE |
| [onnxruntime 1.32.0](https://pypi.org/project/onnxruntime/1.32.0/) | MIT + third-party notices | METADATA / 项目页 |
| [openai 3.76.1](https://pypi.org/project/openai/3.76.1/) | Apache-2.0 | LICENSE |
| [opencv-python-headless 5.1.0.95](https://pypi.org/project/opencv-python-headless/5.1.0.95/) | Apache-2.0 + third-party notices | LICENSE-3RD-PARTY.txt, LICENSE.txt |
| [orjson 3.13.0](https://pypi.org/project/orjson/3.13.0/) | MPL-2.0 AND (Apache-2.0 OR MIT) | LICENSE-APACHE, LICENSE-MIT, LICENSE-MPL-2.0 |
| [packaging 26.4](https://pypi.org/project/packaging/26.4/) | Apache-2.0 OR BSD-2-Clause | LICENSE, LICENSE.APACHE, LICENSE.BSD |
| [peewee 4.5.4](https://pypi.org/project/peewee/4.5.4/) | MIT | LICENSE |
| [pillow 13.0.0](https://pypi.org/project/pillow/13.0.0/) | MIT-CMU | LICENSE |
| [protobuf 7.37.1](https://pypi.org/project/protobuf/7.37.1/) | BSD-3-Clause | LICENSE |
| [psutil 7.2.2](https://pypi.org/project/psutil/7.2.2/) | BSD-3-Clause | LICENSE |
| [pycparser 3.12](https://pypi.org/project/pycparser/3.12/) | BSD-3-Clause | LICENSE |
| [pydantic 2.14.4](https://pypi.org/project/pydantic/2.14.4/) | MIT | LICENSE |
| [pydantic_core 2.50.5](https://pypi.org/project/pydantic_core/2.50.5/) | MIT | LICENSE |
| [Pygments 2.21.1](https://pypi.org/project/Pygments/2.21.1/) | BSD-2-Clause | AUTHORS, LICENSE |
| [pymupdf 1.28.2](https://pypi.org/project/pymupdf/1.28.2/) | AGPL-3.0 or Artifex commercial | COPYING |
| [regex 2026.12.19](https://pypi.org/project/regex/2026.12.19/) | Apache-2.0 AND CNRI-Python | LICENSE.txt |
| [requests 2.34.2](https://pypi.org/project/requests/2.34.2/) | Apache-2.0 | LICENSE, NOTICE |
| [rich 15.0.0](https://pypi.org/project/rich/15.0.0/) | MIT | LICENSE |
| [scikit-image 0.26.0](https://pypi.org/project/scikit-image/0.26.0/) | BSD-3-Clause + file notices | LICENSE.txt |
| [scikit-learn 1.10.0](https://pypi.org/project/scikit-learn/1.10.0/) | BSD-3-Clause | COPYING |
| [scipy 1.18.1](https://pypi.org/project/scipy/1.18.1/) | BSD-3-Clause + bundled libraries | LICENSE.txt |
| [sniffio 1.3.1](https://pypi.org/project/sniffio/1.3.1/) | MIT OR Apache-2.0 | LICENSE, LICENSE.APACHE2, LICENSE.MIT |
| [socksio 1.0.0](https://pypi.org/project/socksio/1.0.0/) | MIT | LICENSE |
| [tenacity 9.2.1](https://pypi.org/project/tenacity/9.2.1/) | Apache-2.0 | LICENSE |
| [threadpoolctl 3.8.0](https://pypi.org/project/threadpoolctl/3.8.0/) | BSD-3-Clause | LICENSE |
| [tifffile 2026.12.12](https://pypi.org/project/tifffile/2026.12.12/) | BSD-3-Clause | LICENSE |
| [tiktoken 0.14.0](https://pypi.org/project/tiktoken/0.14.0/) | MIT | LICENSE |
| [toml 0.10.2](https://pypi.org/project/toml/0.10.2/) | MIT | LICENSE |
| [tqdm 4.70.2](https://pypi.org/project/tqdm/4.70.2/) | MPL-2.0 AND MIT | LICENCE |
| [truststore 0.10.5](https://pypi.org/project/truststore/0.10.5/) | MIT | LICENSE |
| [typing_extensions 4.16.0](https://pypi.org/project/typing_extensions/4.16.0/) | PSF-2.0 | LICENSE |
| [typing-inspection 0.4.5](https://pypi.org/project/typing-inspection/0.4.5/) | MIT | LICENSE |
| [urllib3 2.8.1](https://pypi.org/project/urllib3/2.8.1/) | MIT | LICENSE.txt |
| [xsdata 26.12](https://pypi.org/project/xsdata/26.12/) | MIT | LICENSE, THIRD_PARTY_LICENSES.md |

## 字体原始署名

| 文件 | 名称表中的版权字段 |
|---|---|
| GoNotoKurrent-Bold.ttf | Copyright 2022 The Noto Project Authors (https://github.com/notofonts/latin-greek-cyrillic) |
| GoNotoKurrent-Regular.ttf | Copyright 2022 The Noto Project Authors (https://github.com/notofonts/latin-greek-cyrillic) |
| LXGWWenKaiGB-Regular.1.520.ttf | Copyright 2022-2025 LXGW (https://github.com/lxgw/LxgwWenkaiGB) Copyright 2020 The Klee Project Authors (https://github.com/fontworks-fonts/Klee) |
| NotoSans-Bold.ttf | Copyright 2022 The Noto Project Authors (https://github.com/notofonts/latin-greek-cyrillic) |
| NotoSans-BoldItalic.ttf | Copyright 2022 The Noto Project Authors (https://github.com/notofonts/latin-greek-cyrillic) |
| NotoSans-Italic.ttf | Copyright 2022 The Noto Project Authors (https://github.com/notofonts/latin-greek-cyrillic) |
| NotoSans-Regular.ttf | Copyright 2022 The Noto Project Authors (https://github.com/notofonts/latin-greek-cyrillic) |
| NotoSerif-Bold.ttf | Copyright 2022 The Noto Project Authors (https://github.com/notofonts/latin-greek-cyrillic) |
| NotoSerif-BoldItalic.ttf | Copyright 2022 The Noto Project Authors (https://github.com/notofonts/latin-greek-cyrillic) |
| NotoSerif-Italic.ttf | Copyright 2022 The Noto Project Authors (https://github.com/notofonts/latin-greek-cyrillic) |
| NotoSerif-Regular.ttf | Copyright 2022 The Noto Project Authors (https://github.com/notofonts/latin-greek-cyrillic) |
| SourceHanSansCN-Bold.ttf | © 2014-2021 Adobe (http://www.adobe.com/), with Reserved Font Name 'Source'. |
| SourceHanSansCN-Regular.ttf | © 2014-2021 Adobe (http://www.adobe.com/), with Reserved Font Name 'Source'. |
| SourceHanSerifCN-Bold.ttf | © 2017-2024 Adobe (http://www.adobe.com/), with Reserved Font Name 'Source'. |
| SourceHanSerifCN-Regular.ttf | © 2017-2024 Adobe (http://www.adobe.com/), with Reserved Font Name 'Source'. |
