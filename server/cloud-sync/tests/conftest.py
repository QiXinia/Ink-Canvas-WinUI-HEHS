import os
import secrets
import tempfile
from pathlib import Path

_environment = tempfile.TemporaryDirectory(prefix="inkcloud-test-", ignore_cleanup_errors=True)
root = Path(_environment.name)
os.environ.update(INKCLOUD_SIGNING_KEY=secrets.token_urlsafe(64), INKCLOUD_DATABASE_URL=f"sqlite:///{root / 'cloud.db'}",
                  INKCLOUD_STORAGE="local", INKCLOUD_OBJECT_DIRECTORY=str(root / "objects"), INKCLOUD_PUBLIC_URL="https://testserver")
