"""Audit the opt-in text-link group. Only the temporary POI input loses click metadata."""
import io
import re
import zipfile
from urllib.parse import urlsplit
from xml.etree import ElementTree as ET

import pymupdf

from reference import LIMITS, Skip, sha

DOC_REL = "http://schemas.openxmlformats.org/officeDocument/2006/relationships"
PKG_REL = "{http://schemas.openxmlformats.org/package/2006/relationships}"
WORD = "{http://schemas.openxmlformats.org/wordprocessingml/2006/main}"
DRAW = "{http://schemas.openxmlformats.org/drawingml/2006/main}"
RID = "{" + DOC_REL + "}id"
ALLOWED = {
    "vic": {"www.education.vic.gov.au", "www.betterhealth.vic.gov.au", "raisingchildren.net.au",
            "www.vic.gov.au"},
    "py4e": {"open.umich.edu", "www.dr-chuck.com"},
}


def require(condition, reason):
    if not condition:
        raise Skip("link-" + reason)


def host(address, allowed):
    # Literal public sites only. No URL resolution, file paths, credentials, ports or query strings.
    require(isinstance(address, str) and len(address) <= 512 and re.fullmatch(
        r"https?://[a-z0-9.-]+(?:/[a-zA-Z0-9./_-]*)?(?:#[a-zA-Z0-9_-]+)?", address), "address")
    url = urlsplit(address)
    require(url.netloc in allowed and ".." not in url.path and "//" not in url.path, "host")
    return url.netloc


def xml(data):
    source = data.decode("utf-8-sig", errors="strict")
    require("\0" not in source and not re.search(r"<!\s*(?:DOCTYPE|ENTITY)", source, re.I), "grammar")
    return ET.fromstring(source)


def projected_package(data, catalog):
    """Remove only audited click tags. Keep every visible text node, field, shape and media byte."""
    scope = ALLOWED[catalog]
    fields = {}
    parts = {}
    budget = 24_000_000
    with zipfile.ZipFile(io.BytesIO(data)) as archive:
        require(0 < len(archive.infolist()) <= 2000, "part-count")
        seen = set()
        for info in archive.infolist():
            name = info.filename
            require(re.fullmatch(r"[A-Za-z0-9_./\[\]-]+", name) and not name.startswith("/") and
                    ".." not in name and name.lower() not in seen and not info.flag_bits & 1 and
                    info.compress_type in (0, 8) and 0 <= info.file_size <= budget, "part")
            seen.add(name.lower())
            raw = archive.read(info)
            budget -= len(raw)
            require(budget >= 0 and info.file_size == len(raw), "limit")
            parts[name] = raw
            if name.lower().endswith((".xml", ".rels", ".svg")):
                fields[name] = xml(raw)
                for elem in fields[name].iter():
                    key = elem.tag.rsplit("}", 1)[-1].lower()
                    require(key not in {"hlinkhover", "hlmouseover", "hlinkmouseover", "fldsimple",
                                        "attachedtemplate", "altchunk", "script"}, "action")
                    if key == "instrtext":
                        require(re.fullmatch(r"\s*PAGE(?:\s+\\\*\s+MERGEFORMAT)?\s*", elem.text or ""), "field")
                    require(not any(k.rsplit("}", 1)[-1].lower() in {"action", "onload", "onclick"}
                                    for k in elem.attrib), "action")
    hosts = set()
    links = 0
    for name, root in fields.items():
        if not name.endswith(".rels"):
            continue
        require(root.tag == PKG_REL + "Relationships", "root")
        ids = set()
        remove = set()
        for relation in root:
            identifier = relation.get("Id")
            target = relation.get("Target", "")
            require(relation.tag == PKG_REL + "Relationship" and identifier and identifier not in ids,
                    "relationship")
            ids.add(identifier)
            if relation.get("TargetMode", "Internal") == "Internal":
                require(":" not in target and "\\" not in target and not target.startswith("//"), "resource")
                continue
            require(relation.get("TargetMode") == "External" and
                    relation.get("Type") == DOC_REL + "/hyperlink" and
                    set(relation.attrib) == {"Id", "TargetMode", "Type", "Target"} and
                    re.fullmatch(r"rId[0-9]+", identifier), "resource")
            hosts.add(host(target, scope))
            remove.add(identifier)
        if not remove:
            continue
        word = name == "word/_rels/document.xml.rels"
        require(word or re.fullmatch(r"ppt/slides/_rels/slide[0-9]+\.xml\.rels", name), "location")
        owner = name.replace("_rels/", "")[:-5]
        require(owner in fields, "owner")
        node = fields[owner]
        parent = {c: p for p in node.iter() for c in p}
        found = []
        for element in node.iter():
            for attr, value in element.attrib.items():
                if not attr.startswith("{" + DOC_REL + "}") or value not in remove:
                    continue
                require(attr == RID, "data-link")
                if word:
                    require(element.tag == WORD + "hyperlink" and element in parent and
                            parent[element].tag == WORD + "p" and
                            set(element.attrib) <= {RID, WORD + "history", WORD + "anchor"}, "nontext")
                    require(all(item.tag.rsplit("}", 1)[-1] not in
                                {"drawing", "pict", "object", "control", "instrText"} for item in element.iter()),
                            "nontext")
                else:
                    require(element.tag == DRAW + "hlinkClick" and set(element.attrib) == {RID} and
                            not len(element), "nontext")
                    owner_node = element
                    for enclosing in ("rPr", "r", "p"):
                        owner_node = parent.get(owner_node)
                        require(owner_node is not None and owner_node.tag == DRAW + enclosing, "nontext")
                found.append(value)
        require(sorted(found) == sorted(remove), "references")
        # These resources use simple, UTF-8, self-closing Relationships. Recheck the entire XML after edits.
        for identifier in sorted(remove):
            pattern = rb'<Relationship\b(?=[^>]*\bId="' + identifier.encode() + rb'")[^>]+/>'
            parts[name], changes = re.subn(pattern, b"", parts[name])
            require(changes == 1, "relationship-format")
        clean = xml(parts[name])
        require([r.attrib for r in clean] == [r.attrib for r in root if r.get("Id") not in remove], "relationship-edit")
        opening = rb"<w:hyperlink\b[^>]*>" if word else rb"<a:hlinkClick\b[^>]*/>"
        body, changes = re.subn(opening, b"", parts[owner])
        require(changes == len(remove), "markup")
        if word:
            body = body.replace(b"</w:hyperlink>", b"")
        edited = xml(body)
        require(list(node.itertext()) == list(edited.itertext()), "text-drift")
        require(not any(e.get(RID) in remove for e in edited.iter()), "leftover")
        parts[owner] = body
        links += len(remove)
    require(0 < links <= 24, "count")
    buffer = io.BytesIO()
    # Deterministic, private ZIP. It is never a source document or an input to the mobile reader.
    with zipfile.ZipFile(buffer, "w") as out:
        for key, raw in parts.items():
            out.writestr(zipfile.ZipInfo(key), raw, compress_type=zipfile.ZIP_DEFLATED)
    projected = buffer.getvalue()
    require(len(projected) <= 2_000_000, "staging-size")
    return projected, {"links": links, "hosts": sorted(hosts), "projection": sha(projected)}


def printed_bookmarks(doc):
    """Resolve only PDF outline entries pointing to literal page coordinates inside this document."""
    entries = doc.get_toc(simple=False)
    require(len(entries) <= 80, "pdf-outline-count")
    outlines = {item[3].get("xref") for item in entries}
    checked = set()
    for _, _, page, dest in entries:
        entry = dest.get("xref")
        require(dest.get("kind") == pymupdf.LINK_GOTO and 1 <= page <= len(doc) and entry and
                set(doc.xref_get_keys(entry)) <= {"Title", "Parent", "Dest", "A", "Prev", "Next",
                                                  "Count", "First", "Last"},
                "pdf-outline")
        for direction in ("Prev", "Next", "First", "Last"):
            kind, value = doc.xref_get_key(entry, direction)
            require(kind == "null" or kind == "xref" and int(value.split()[0]) in outlines, "pdf-outline-next")
        kind, coords = doc.xref_get_key(entry, "Dest")
        if kind == "null":
            kind, target = doc.xref_get_key(entry, "A")
            require(kind == "xref", "pdf-outline-action")
            action = int(target.split()[0])
            require(set(doc.xref_get_keys(action)) == {"S", "D"} and
                    doc.xref_get_key(action, "S") == ("name", "/GoTo"), "pdf-outline-link")
            kind, coords = doc.xref_get_key(action, "D")
            checked.add(action)
        else:
            require(doc.xref_get_key(entry, "A")[0] == "null", "pdf-outline-ambiguous")
        expected = r"\[" + str(doc.page_xref(page - 1)) + r" 0 R/XYZ(?: -?[0-9.]+){3}\]"
        require(kind == "array" and re.fullmatch(expected, coords), "pdf-outline-target")
        checked.add(entry)
    return checked


def check_pdf(data, details):
    """Inspect original PDF link annotations without activating any. Never follow, open or fetch links."""
    with pymupdf.open(stream=data, filetype="pdf") as doc:
        require(not doc.needs_pass and not doc.is_repaired and 1 <= len(doc) <= 40 and
                doc.xref_length() <= 12000, "pdf-structure")
        bookmarks = printed_bookmarks(doc)
        permitted = set()
        count = 0
        for page in doc:
            for annot in page.get_links():
                xref = annot["xref"]
                require(annot["kind"] == pymupdf.LINK_URI and xref > 0 and
                        doc.xref_get_key(xref, "Subtype") == ("name", "/Link") and
                        doc.xref_get_key(xref, "A/S") == ("name", "/URI"), "pdf-action")
                uri_type, address = doc.xref_get_key(xref, "A/URI")
                require(uri_type == "string" and address == annot["uri"], "pdf-target")
                host(address, details["hosts"])
                kind, action = doc.xref_get_key(xref, "A")
                if kind == "xref":
                    owner = int(action.split()[0])
                    action = doc.xref_object(owner, compressed=True)
                else:
                    require(kind == "dict", "pdf-owner")
                    owner = xref
                require(action in {"<</Type/Action/S/URI/URI(" + address + ")>>",
                                   "<</S/URI/URI(" + address + ")>>"}, "pdf-action")
                permitted.add(owner)
                count += 1
                require(count <= 48, "pdf-count")
        for i in range(1, doc.xref_length()):
            try:
                item = doc.xref_object(i)
            except RuntimeError as error:
                if "cannot find object in xref" in str(error):
                    continue
                raise
            require(not LIMITS.search(item) and "/OpenAction" not in item, "pdf-active")
            if re.search(r"/(?:GoTo|Next|Dest)\b", item):
                require(i in bookmarks, "pdf-active")
            if re.search(r"/URI\b", item):
                require(i in permitted and len(re.findall(r"/URI\b", item)) == 2, "pdf-unverified")
        details["pdfLinks"] = count
        return len(doc)
