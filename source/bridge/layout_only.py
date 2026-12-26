# SPDX-License-Identifier: AGPL-3.0-only
# Copyright 2026 PDF stdio bridge contributors
"""QA reference render. Use exactly the same PDF pipeline except the final
addition of navigation annotations. The harness supplies recorded answers."""
from pathlib import Path
import sys

if __name__ == "__main__":
    sys.path.insert(0, str(Path(__file__).resolve().parent))
    import pdf_stdio

    pdf_stdio.restore_navigation = lambda *args: None
    pdf_stdio.main()
