# Makes the PDF manual from docs/manual.md with Chrome. Needs: pip install markdown pikepdf
import base64, os, re, subprocess, sys, tempfile, markdown, pikepdf
root = os.path.dirname(os.path.dirname(os.path.abspath(__file__))); out = sys.argv[1]; chrome = os.environ.get("CHROME", "google-chrome")
body = markdown.markdown(open(f"{root}/docs/manual.md", encoding="utf-8").read(), extensions=["tables", "sane_lists", "toc"])
body = re.sub(r'src="([^"]+)"', lambda m: 'src="data:image/png;base64,' + base64.b64encode(open(f"{root}/docs/{m[1]}", "rb").read()).decode() + '"', body)
css = "@page{size:letter;margin:16mm 18mm}body{font:11pt/1.45 sans-serif;color:#1d1b18}h1{font-size:22pt;margin:0 0 8pt}h2{font-size:15pt;margin:18pt 0 6pt;break-after:avoid}p,li{margin:5pt 0}table{border-collapse:collapse;width:100%;margin:8pt 0}th,td{text-align:left;vertical-align:top;border-bottom:1px solid #cfc9bf;padding:5pt 8pt 5pt 0}td:first-child{width:32%}tr{break-inside:avoid}.pics{margin:12pt 0;text-align:center}.pics img{height:62mm;margin:0 6pt}img{max-width:100%}h3{font-size:12pt;margin:14pt 0 4pt;break-after:avoid}code{font-size:10pt}a{color:inherit}"
with tempfile.TemporaryDirectory() as d:
    open(f"{d}/m.html", "w", encoding="utf-8").write(f"<!doctype html><html lang=en><meta charset=utf-8><title>USB Focus Control manual</title><style>{css}</style>{body}")
    subprocess.run([chrome, "--headless", "--no-sandbox", "--disable-gpu", "--no-pdf-header-footer", f"--print-to-pdf={d}/m.pdf", f"file://{d}/m.html"], check=True, stderr=subprocess.DEVNULL)
    with pikepdf.open(f"{d}/m.pdf") as p:
        for k in list(p.docinfo.keys()): del p.docinfo[k]
        p.docinfo["/Title"] = "USB Focus Control manual"
        if "/Metadata" in p.Root: del p.Root["/Metadata"]
        p.save(out, deterministic_id=True)
