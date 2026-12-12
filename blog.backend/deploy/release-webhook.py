"""将通过验签的发布通知交给本机的博客更新服务。"""

import hmac
import os
import re
import subprocess
import time
from http.server import BaseHTTPRequestHandler, HTTPServer


class ReleaseWebhook(BaseHTTPRequestHandler):
    timeout = 5

    def do_POST(self):
        if self.path != "/blog/release":
            self.send_error(404)
            return
        if self.headers.get("Content-Length", "0") != "0" or "Transfer-Encoding" in self.headers:
            self.send_error(400)
            return

        timestamp = self.headers.get("X-Blog-Timestamp", "")
        signature = self.headers.get("X-Blog-Signature", "")
        if not re.fullmatch(r"[0-9]{10}", timestamp) or not re.fullmatch(r"[0-9a-f]{64}", signature):
            self.send_error(401)
            return

        expected = hmac.digest(self.server.secret, f"blog-release:{timestamp}".encode(), "sha256").hex()
        if abs(time.time() - int(timestamp)) > 300 or not hmac.compare_digest(signature, expected):
            self.send_error(401)
            return

        try:
            subprocess.run(
                ["systemctl", "--user", "start", "--no-block", "blog-update.service"],
                check=True,
                timeout=5,
            )
        except (OSError, subprocess.SubprocessError):
            self.send_error(503)
            return

        self.send_response(202)
        self.send_header("Content-Length", "0")
        self.end_headers()


if __name__ == "__main__":
    secret = os.environ.get("BLOG_RELEASE_WEBHOOK_SECRET", "").encode()
    if len(secret) < 32:
        raise SystemExit("BLOG_RELEASE_WEBHOOK_SECRET 至少需要 32 字节。")

    with HTTPServer(("127.0.0.1", 31089), ReleaseWebhook) as server:
        server.secret = secret
        server.serve_forever()
