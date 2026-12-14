# ported from wayland's src/scanner.c, MIT licence:
#   Copyright (c) 2008-2012 Kristian Hoegsberg
#   Copyright (c) 2010-2012 Intel Corporation
#   Copyright (c) 2011 Benjamin Franzke
#   Copyright (c) 2012 Collabora, Ltd.
#   Permission is hereby granted, free of charge, to any person obtaining a copy of this software and associated
#   documentation files (the "Software"), to deal in the Software without restriction, including without limitation
#   the rights to use, copy, modify, merge, publish, distribute, sublicense, and/or sell copies of the Software, and to
#   permit persons to whom the Software is furnished to do so, subject to the following conditions:
#   The above copyright notice and this permission notice (including the next paragraph) shall be included in all
#   copies or substantial portions of the Software.
#   THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR IMPLIED, INCLUDING BUT NOT LIMITED TO
#   THE WARRANTIES OF MERCHANTABILITY, FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
#   AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER LIABILITY, WHETHER IN AN ACTION OF
#   CONTRACT, TORT OR OTHERWISE, ARISING FROM, OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS
#   IN THE SOFTWARE.
# windows cross builds need a scanner on PATH and protocol output must match the sysroot - xlinka
import sys
import xml.parsers.expat

PROGRAM_NAME = "wayland-scanner"
WAYLAND_VERSION = "1.24.0"
SPACES = " \t\n\v\f\r"
INT_MAX = 2147483647

NEW_ID, INT, UNSIGNED, FIXED, STRING, OBJECT, ARRAY, FD = range(8)
ARG_TYPES = {"int": INT, "uint": UNSIGNED, "fixed": FIXED, "string": STRING, "array": ARRAY, "fd": FD,
             "new_id": NEW_ID, "object": OBJECT}
CLIENT, SERVER = 0, 1


class Failed(Exception):
    pass


class Desc:
    def __init__(self, summary):
        self.summary, self.text = summary, None


class Protocol:
    def __init__(self):
        self.name = self.uppercase_name = self.copyright = self.description = None
        self.interfaces, self.type_index, self.null_run_length, self.core_headers = [], 0, 0, False


class Interface:
    def __init__(self, line, name, version):
        self.line, self.name, self.uppercase_name, self.version = line, name, name.upper(), version
        self.since, self.description = 1, None
        self.requests, self.events, self.enums = [], [], []


class Message:
    def __init__(self, line, name):
        self.line, self.name, self.uppercase_name = line, name, name.upper()
        self.args, self.arg_count, self.new_id_count = [], 0, 0
        self.type_index = self.all_null = self.destructor = 0
        self.since, self.deprecated_since, self.description = 0, 0, None


class Arg:
    def __init__(self, name):
        self.name, self.type, self.nullable = name, None, 0
        self.interface_name = self.summary = self.enumeration_name = None


class Enum:
    def __init__(self, name):
        self.name, self.uppercase_name, self.entries = name, name.upper(), []
        self.description, self.bitfield, self.since = None, False, 1


class Entry:
    def __init__(self, name, value):
        self.name, self.uppercase_name, self.value = name, name.upper(), value
        self.summary, self.since, self.deprecated_since, self.description = None, 0, 0, None


def blen(s):
    return len(s.encode("utf-8"))


def indent(n):
    return "\t" * (n // 8) + " " * (n % 8)


def strtouint(s):
    # strtol base 10, whole string, 0 to INT_MAX, anything else is -1
    t = s.lstrip(SPACES)
    body = t[1:] if t[:1] in ("+", "-") else t
    if not body or not body.isascii() or not body.isdigit():
        return -1
    v = int(t)
    return v if 0 <= v <= INT_MAX else -1


class Scanner:
    def __init__(self, filename):
        self.filename = filename
        self.line = 0
        self.protocol = Protocol()
        self.interface = self.message = self.enumeration = self.entry = self.description = None
        self.chars = []
        self.char_len = 0
        self.out = []

    def fail(self, msg, line=None):
        sys.stderr.write("%s:%d: error: %s\n" % (self.filename, self.line if line is None else line, msg))
        raise Failed()

    def warn(self, msg, line=None):
        sys.stderr.write("%s:%d: warning: %s\n" % (self.filename, self.line if line is None else line, msg))

    def p(self, s):
        self.out.append(s)

    def validate_identifier(self, s, trailing):
        if not s:
            self.fail("element name is empty")
        for n, c in enumerate(s):
            alpha = ("a" <= c <= "z") or ("A" <= c <= "Z")
            digit = "0" <= c <= "9"
            leading = n == 0 and not trailing
            if alpha or c == "_" or (not leading and digit):
                continue
            if trailing:
                self.fail("'%s' is not a valid trailing identifier part" % s)
            self.fail("'%s' is not a valid standalone identifier" % s)

    def version_from_since(self, since):
        if since is None:
            return 1
        v = strtouint(since)
        if v == -1:
            self.fail("invalid integer (%s)\n" % since)
        elif v > self.interface.version:
            self.fail("since (%u) larger than version (%u)\n" % (v, self.interface.version))
        return v

    def version_from_deprecated_since(self, dep):
        if dep is None:
            return 0
        v = strtouint(dep)
        if v == -1:
            self.fail("invalid integer (%s)\n" % dep)
        elif v > self.interface.version:
            self.fail("deprecated-since (%u) larger than version (%u)\n" % (v, self.interface.version))
        return v

    def start(self, element, atts):
        self.line = self.parser.CurrentLineNumber
        name = atts.get("name")
        version = 0
        if "version" in atts:
            version = strtouint(atts["version"])
            if version == -1:
                self.fail("wrong version (%s)" % atts["version"])
        typ, value, iface = atts.get("type"), atts.get("value"), atts.get("interface")
        summary, since, dep = atts.get("summary"), atts.get("since"), atts.get("deprecated-since")
        allow_null, enum_name, bitfield = atts.get("allow-null"), atts.get("enum"), atts.get("bitfield")
        self.chars, self.char_len = [], 0
        pr = self.protocol
        if element == "protocol":
            if name is None:
                self.fail("no protocol name given")
            self.validate_identifier(name, False)
            pr.name, pr.uppercase_name = name, name.upper()
        elif element == "copyright":
            pass
        elif element == "interface":
            if name is None:
                self.fail("no interface name given")
            if version == 0:
                self.fail("no interface version given")
            self.validate_identifier(name, False)
            self.interface = Interface(self.line, name, version)
            pr.interfaces.append(self.interface)
        elif element in ("request", "event"):
            if name is None:
                self.fail("no request name given")
            self.validate_identifier(name, False)
            m = Message(self.line, name)
            (self.interface.requests if element == "request" else self.interface.events).append(m)
            if typ == "destructor":
                m.destructor = 1
            v = self.version_from_since(since)
            if v < self.interface.since:
                self.warn("since version not increasing\n")
            self.interface.since = v
            m.since = v
            v = self.version_from_deprecated_since(dep)
            if v > 0 and v <= m.since:
                self.fail("deprecated-since version (%d) smaller or equal to since version (%u)\n" % (v, m.since))
            m.deprecated_since = v
            if name == "destroy" and not m.destructor:
                self.fail("destroy request should be destructor type")
            self.message = m
        elif element == "arg":
            if name is None:
                self.fail("no argument name given")
            self.validate_identifier(name, False)
            a = Arg(name)
            if typ not in ARG_TYPES:
                self.fail("unknown type (%s)" % ("(null)" if typ is None else typ))
            a.type = ARG_TYPES[typ]
            if a.type == NEW_ID:
                self.message.new_id_count += 1
            if a.type in (NEW_ID, OBJECT):
                if iface:
                    self.validate_identifier(iface, False)
                    a.interface_name = iface
            elif iface is not None:
                self.fail("interface attribute not allowed for type %s" % typ)
            if allow_null:
                if allow_null == "true":
                    a.nullable = 1
                elif allow_null != "false":
                    self.fail("invalid value for allow-null attribute (%s)" % allow_null)
                if a.type not in (STRING, OBJECT):
                    self.fail("allow-null is only valid for objects, strings, and arrays")
            a.enumeration_name = enum_name if enum_name else None
            if summary:
                a.summary = summary
            self.message.args.append(a)
            self.message.arg_count += 1
        elif element == "enum":
            if name is None:
                self.fail("no enum name given")
            self.validate_identifier(name, True)
            e = Enum(name)
            if bitfield is None or bitfield == "false":
                e.bitfield = False
            elif bitfield == "true":
                e.bitfield = True
            else:
                self.fail("invalid value (%s) for bitfield attribute (only true/false are accepted)" % bitfield)
            self.interface.enums.append(e)
            self.enumeration = e
        elif element == "entry":
            if name is None:
                self.fail("no entry name given")
            self.validate_identifier(name, True)
            if value is None:
                self.fail("no entry value given")
            en = Entry(name, value)
            v = self.version_from_since(since)
            if v < self.enumeration.since:
                self.warn("since version not increasing\n")
            self.enumeration.since = v
            en.since = v
            v = self.version_from_deprecated_since(dep)
            if v > 0 and v <= en.since:
                self.fail("deprecated-since version (%d) smaller or equal to since version (%u)\n" % (v, en.since))
            en.deprecated_since = v
            en.summary = summary if summary else None
            self.enumeration.entries.append(en)
            self.entry = en
        elif element == "description":
            if summary is None:
                self.fail("description without summary")
            d = Desc(summary)
            if self.message:
                self.message.description = d
            elif self.entry:
                self.entry.description = d
            elif self.enumeration:
                self.enumeration.description = d
            elif self.interface:
                self.interface.description = d
            else:
                self.protocol.description = d
            self.description = d

    def find_enumeration(self, interface, attr):
        idx = 0
        for j in range(len(attr) - 1):
            if attr[j] == ".":
                idx = j
        if idx > 0:
            enum_name = attr[idx + 1:]
            for i in self.protocol.interfaces:
                if len(i.name) >= idx and i.name[:idx] == attr[:idx]:
                    for e in i.enums:
                        if e.name == enum_name:
                            return e
        elif interface:
            for e in interface.enums:
                if e.name == attr:
                    return e
        return None

    def verify_arguments(self, interface, messages):
        for m in messages:
            for a in m.args:
                if not a.enumeration_name:
                    continue
                e = self.find_enumeration(interface, a.enumeration_name)
                if a.type == INT:
                    if e and e.bitfield:
                        self.fail("bitfield-style enum must only be referenced by uint")
                elif a.type != UNSIGNED:
                    self.fail("enumeration-style argument has wrong type")

    def end(self, name):
        text = "".join(self.chars)
        if name == "copyright":
            self.protocol.copyright = text
        elif name == "description":
            self.description.text = text
            self.description = None
        elif name in ("request", "event"):
            self.message = None
        elif name == "enum":
            if not self.enumeration.entries:
                self.fail("enumeration %s was empty" % self.enumeration.name)
            self.enumeration = None
        elif name == "entry":
            self.entry = None
        elif name == "protocol":
            for i in self.protocol.interfaces:
                self.verify_arguments(i, i.requests)
                self.verify_arguments(i, i.events)

    def data(self, s):
        self.char_len += blen(s)
        if self.char_len > 8192:
            sys.stderr.write("too much character data")
            raise Failed()
        self.chars.append(s)

    def parse(self, raw):
        self.parser = xml.parsers.expat.ParserCreate()
        self.parser.StartElementHandler = self.start
        self.parser.EndElementHandler = self.end
        self.parser.CharacterDataHandler = self.data
        try:
            self.parser.Parse(raw, True)
        except xml.parsers.expat.ExpatError as e:
            sys.stderr.write("Error parsing XML at line %d col %d: %s\n" % (
                self.parser.ErrorLineNumber, self.parser.ErrorColumnNumber, xml.parsers.expat.ErrorString(e.code)))
            raise Failed()

    # preserve scanner.c output spacing - xlinka
    def format_text_to_comment(self, text, standalone):
        bol, start, started = True, 0, not standalone
        n = len(text)
        for i in range(n + 1):
            c = text[i] if i < n else "\0"
            if bol and c in (" ", "\t"):
                continue
            elif bol:
                bol, start = False, i
            if c == "\n" or (c == "\0" and start != i):
                self.p("%s%s%s\n" % (" *" if started else "/*", " " if i > start else "", text[start:i]))
                bol, started = True, True
        if started and standalone:
            self.p(" */\n\n")

    def desc_dump(self, desc, buf):
        col, i = 0, 0
        while buf[i] != "*":
            col = (col + 8) & ~7 if buf[i] == "\t" else col + 1
            i += 1
        self.p(buf)
        if desc is None:
            self.p("(none)\n")
            return
        startcol = col
        col += blen(buf[i:])
        hang = "\t" if col - startcol > 2 else " "
        i, n = 0, len(desc)
        while i < n:
            k, newlines = i, 0
            while i < n and desc[i] in SPACES:
                if desc[i] == "\n":
                    newlines += 1
                i += 1
            if i >= n:
                break
            j = i
            while i < n and desc[i] not in SPACES:
                i += 1
            word = desc[j:i]
            if newlines > 1:
                self.p("\n%s*" % indent(startcol))
            if newlines > 1 or col + blen(word) > 72:
                self.p("\n%s*%s" % (indent(startcol), hang))
                col = startcol
            if col > startcol and k > 0:
                self.p(" ")
                col += 1
            self.p(word)
            col += blen(word)
        self.p("\n")

    def emit_opcodes(self, messages, i):
        if not messages:
            return
        for n, m in enumerate(messages):
            self.p("#define %s_%s %d\n" % (i.uppercase_name, m.uppercase_name, n))
        self.p("\n")

    def emit_opcode_versions(self, messages, i):
        for m in messages:
            self.p("/**\n * @ingroup iface_%s\n */\n" % i.name)
            self.p("#define %s_%s_SINCE_VERSION %d\n" % (i.uppercase_name, m.uppercase_name, m.since))
        self.p("\n")

    @staticmethod
    def ctype(a):
        if a.type in (NEW_ID, UNSIGNED):
            return "uint32_t "
        if a.type == FIXED:
            return "wl_fixed_t "
        if a.type == STRING:
            return "const char *"
        if a.type == OBJECT:
            return "struct %s *" % a.interface_name
        if a.type == ARRAY:
            return "struct wl_array *"
        return "int32_t "

    def emit_stubs(self, messages, i):
        nm = i.name
        self.p("/** @ingroup iface_%s */\n" % nm)
        self.p("static inline void\n%s_set_user_data(struct %s *%s, void *user_data)\n{\n"
               "\twl_proxy_set_user_data((struct wl_proxy *) %s, user_data);\n}\n\n" % (nm, nm, nm, nm))
        self.p("/** @ingroup iface_%s */\n" % nm)
        self.p("static inline void *\n%s_get_user_data(struct %s *%s)\n{\n"
               "\treturn wl_proxy_get_user_data((struct wl_proxy *) %s);\n}\n\n" % (nm, nm, nm, nm))
        self.p("static inline uint32_t\n%s_get_version(struct %s *%s)\n{\n"
               "\treturn wl_proxy_get_version((struct wl_proxy *) %s);\n}\n\n" % (nm, nm, nm, nm))
        has_destructor = any(m.destructor for m in messages)
        has_destroy = any(m.name == "destroy" for m in messages)
        if not has_destructor and has_destroy:
            self.fail("interface '%s' has method named destroy but no destructor" % nm, i.line)
        if not has_destroy and nm != "wl_display":
            self.p("/** @ingroup iface_%s */\n" % nm)
            self.p("static inline void\n%s_destroy(struct %s *%s)\n{\n"
                   "\twl_proxy_destroy((struct wl_proxy *) %s);\n}\n\n" % (nm, nm, nm, nm))
        if not messages:
            return
        for m in messages:
            if m.new_id_count > 1:
                self.warn("request '%s::%s' has more than one new_id arg, not emitting stub\n" % (nm, m.name), m.line)
                continue
            ret = None
            for a in m.args:
                if a.type == NEW_ID:
                    ret = a
            self.p("/**\n * @ingroup iface_%s\n" % nm)
            if m.description and m.description.text:
                self.format_text_to_comment(m.description.text, False)
            self.p(" */\n")
            if ret and ret.interface_name is None:
                self.p("static inline void *\n")
            elif ret:
                self.p("static inline struct %s *\n" % ret.interface_name)
            else:
                self.p("static inline void\n")
            self.p("%s_%s(struct %s *%s" % (nm, m.name, nm, nm))
            for a in m.args:
                if a.type == NEW_ID and a.interface_name is None:
                    self.p(", const struct wl_interface *interface, uint32_t version")
                    continue
                elif a.type == NEW_ID:
                    continue
                self.p(", " + self.ctype(a) + a.name)
            self.p(")\n{\n")
            self.p("\t")
            if ret:
                self.p("struct wl_proxy *%s;\n\n\t%s = " % (ret.name, ret.name))
            self.p("wl_proxy_marshal_flags((struct wl_proxy *) %s,\n\t\t\t %s_%s" % (nm, i.uppercase_name, m.uppercase_name))
            if ret:
                self.p(", &%s_interface" % ret.interface_name if ret.interface_name else ", interface")
            else:
                self.p(", NULL")
            if ret and ret.interface_name is None:
                self.p(", version")
            else:
                self.p(", wl_proxy_get_version((struct wl_proxy *) %s)" % nm)
            self.p(", %s" % ("WL_MARSHAL_FLAG_DESTROY" if m.destructor else "0"))
            for a in m.args:
                if a.type == NEW_ID:
                    if a.interface_name is None:
                        self.p(", interface->name, version")
                    self.p(", NULL")
                else:
                    self.p(", %s" % a.name)
            self.p(");\n")
            if ret and ret.interface_name is None:
                self.p("\n\treturn (void *) %s;\n" % ret.name)
            elif ret:
                self.p("\n\treturn (struct %s *) %s;\n" % (ret.interface_name, ret.name))
            self.p("}\n\n")

    def emit_event_wrappers(self, messages, i):
        if i.name == "wl_display":
            return
        for m in messages:
            self.p("/**\n * @ingroup iface_%s\n * Sends an %s event to the client owning the resource.\n" % (i.name, m.name))
            self.p(" * @param resource_ The client's resource\n")
            for a in m.args:
                if a.summary:
                    self.p(" * @param %s %s\n" % (a.name, a.summary))
            self.p(" */\n")
            self.p("static inline void\n%s_send_%s(struct wl_resource *resource_" % (i.name, m.name))
            for a in m.args:
                self.p(", ")
                self.p("struct wl_resource *" if a.type in (NEW_ID, OBJECT) else self.ctype(a))
                self.p(a.name)
            self.p(")\n{\n\twl_resource_post_event(resource_, %s_%s" % (i.uppercase_name, m.uppercase_name))
            for a in m.args:
                self.p(", %s" % a.name)
            self.p(");\n")
            self.p("}\n\n")

    def emit_validator(self, i, e):
        self.p("#ifndef %s_%s_ENUM_IS_VALID\n" % (i.uppercase_name, e.uppercase_name))
        self.p("#define %s_%s_ENUM_IS_VALID\n" % (i.uppercase_name, e.uppercase_name))
        self.p("/**\n * @ingroup iface_%s\n * Validate a %s %s value.\n *\n * @return true on success, false on error.\n"
               " * @ref %s_%s\n */\nstatic inline bool\n%s_%s_is_valid(uint32_t value, uint32_t version) {\n"
               % (i.name, i.name, e.name, i.name, e.name, i.name, e.name))
        if e.bitfield:
            self.p("\tuint32_t valid = 0;\n")
            for en in e.entries:
                self.p("\tif (version >= %d)\n\t\tvalid |= %s_%s_%s;\n" % (en.since, i.uppercase_name, e.uppercase_name, en.uppercase_name))
            self.p("\treturn (value & ~valid) == 0;\n")
        else:
            self.p("\tswitch (value) {\n")
            for en in e.entries:
                self.p("\tcase %s%s_%s_%s:\n\t\treturn version >= %d;\n" % (
                    "(uint32_t)" if en.value[:1] == "-" else "", i.uppercase_name, e.uppercase_name, en.uppercase_name, en.since))
            self.p("\tdefault:\n\t\treturn false;\n\t}\n")
        self.p("}\n")
        self.p("#endif /* %s_%s_ENUM_IS_VALID */\n\n" % (i.uppercase_name, e.uppercase_name))

    def emit_enumerations(self, i, with_validators):
        for e in i.enums:
            desc = e.description
            self.p("#ifndef %s_%s_ENUM\n" % (i.uppercase_name, e.uppercase_name))
            self.p("#define %s_%s_ENUM\n" % (i.uppercase_name, e.uppercase_name))
            if desc:
                self.p("/**\n")
                self.p(" * @ingroup iface_%s\n" % i.name)
                self.format_text_to_comment(desc.summary, False)
                if desc.text:
                    self.format_text_to_comment(desc.text, False)
                self.p(" */\n")
            self.p("enum %s_%s {\n" % (i.name, e.name))
            for en in e.entries:
                desc = en.description
                if en.summary or en.since > 1 or desc:
                    self.p("\t/**\n")
                    if en.summary:
                        self.p("\t * %s\n" % en.summary)
                    if desc:
                        self.p("\t * %s\n" % desc.summary)
                        self.p("\t *\n")
                        if desc.text:
                            self.desc_dump(desc.text, "\t * ")
                    if en.since > 1:
                        self.p("\t * @since %d\n" % en.since)
                    if en.deprecated_since > 0:
                        self.p("\t * @deprecated Deprecated since version %d\n" % en.deprecated_since)
                    self.p("\t */\n")
                self.p("\t%s_%s_%s = %s,\n" % (i.uppercase_name, e.uppercase_name, en.uppercase_name, en.value))
            self.p("};\n")
            for en in e.entries:
                if en.since == 1:
                    continue
                self.p("/**\n * @ingroup iface_%s\n */\n" % i.name)
                self.p("#define %s_%s_%s_SINCE_VERSION %d\n" % (i.uppercase_name, e.uppercase_name, en.uppercase_name, en.since))
            self.p("#endif /* %s_%s_ENUM */\n\n" % (i.uppercase_name, e.uppercase_name))
            if with_validators:
                self.emit_validator(i, e)

    def emit_structs(self, messages, i, side):
        if not messages:
            return
        kind = "interface" if side == SERVER else "listener"
        self.p("/**\n")
        self.p(" * @ingroup iface_%s\n" % i.name)
        self.p(" * @struct %s_%s\n" % (i.name, kind))
        self.p(" */\n")
        self.p("struct %s_%s {\n" % (i.name, kind))
        for m in messages:
            md = m.description
            self.p("\t/**\n")
            if md:
                if md.summary:
                    self.p("\t * %s\n" % md.summary)
                self.p("\t *\n")
                self.desc_dump(md.text, "\t * ")
            for a in m.args:
                if side == SERVER and a.type == NEW_ID and a.interface_name is None:
                    self.p("\t * @param interface name of the objects interface\n"
                           "\t * @param version version of the objects interface\n")
                if a.summary:
                    self.p("\t * @param %s %s\n" % (a.name, a.summary))
            if m.since > 1:
                self.p("\t * @since %d\n" % m.since)
            if m.deprecated_since > 0:
                self.p("\t * @deprecated Deprecated since version %d\n" % m.deprecated_since)
            self.p("\t */\n")
            self.p("\tvoid (*%s)(" % m.name)
            n = len(m.name) + 17
            if side == SERVER:
                self.p("struct wl_client *client,\n%sstruct wl_resource *resource" % indent(n))
            else:
                self.p("void *data,\n")
                self.p("%sstruct %s *%s" % (indent(n), i.name, i.name))
            for a in m.args:
                self.p(",\n%s" % indent(n))
                if side == SERVER and a.type == OBJECT:
                    self.p("struct wl_resource *")
                elif side == SERVER and a.type == NEW_ID and a.interface_name is None:
                    self.p("const char *interface, uint32_t version, uint32_t ")
                elif side == CLIENT and a.type == OBJECT and a.interface_name is None:
                    self.p("void *")
                elif side == CLIENT and a.type == NEW_ID:
                    self.p("struct %s *" % a.interface_name)
                else:
                    self.p(self.ctype(a))
                self.p(a.name)
            self.p(");\n")
        self.p("};\n\n")
        if side == CLIENT:
            self.p("/**\n * @ingroup iface_%s\n */\n" % i.name)
            self.p("static inline int\n%s_add_listener(struct %s *%s,\n%sconst struct %s_listener *listener, void *data)\n"
                   "{\n\treturn wl_proxy_add_listener((struct wl_proxy *) %s,\n%s(void (**)(void)) listener, data);\n}\n\n"
                   % (i.name, i.name, i.name, indent(14 + len(i.name)), i.name, i.name, indent(37)))

    def types_forward(self, messages, types):
        pr = self.protocol
        for m in messages:
            length = 0
            m.all_null = 1
            for a in m.args:
                length += 1
                if a.type in (NEW_ID, OBJECT):
                    if not a.interface_name:
                        continue
                    m.all_null = 0
                    types.append(a.interface_name)
            if m.all_null and length > pr.null_run_length:
                pr.null_run_length = length

    def emit_mainpage_blurb(self):
        pr = self.protocol
        self.p("/**\n * @page page_%s The %s protocol\n" % (pr.name, pr.name))
        if pr.description:
            if pr.description.summary:
                self.p(" * %s\n *\n" % pr.description.summary)
            if pr.description.text:
                self.p(" * @section page_desc_%s Description\n" % pr.name)
                self.format_text_to_comment(pr.description.text, False)
                self.p(" *\n")
        self.p(" * @section page_ifaces_%s Interfaces\n" % pr.name)
        for i in pr.interfaces:
            self.p(" * - @subpage page_iface_%s - %s\n" % (
                i.name, i.description.summary if i.description and i.description.summary else ""))
        if pr.copyright:
            self.p(" * @section page_copyright_%s Copyright\n" % pr.name)
            self.p(" * <pre>\n")
            self.format_text_to_comment(pr.copyright, False)
            self.p(" * </pre>\n")
        self.p(" */\n")

    def emit_header(self, side):
        pr = self.protocol
        s = "SERVER" if side == SERVER else "CLIENT"
        if side == SERVER:
            inc = "wayland-server-core.h" if pr.core_headers else "wayland-server.h"
        else:
            inc = "wayland-client-core.h" if pr.core_headers else "wayland-client.h"
        self.p("/* Generated by %s %s */\n\n" % (PROGRAM_NAME, WAYLAND_VERSION))
        self.p("#ifndef %s_%s_PROTOCOL_H\n#define %s_%s_PROTOCOL_H\n\n#include <stdint.h>\n#include <stddef.h>\n"
               "#include \"%s\"\n\n#ifdef  __cplusplus\nextern \"C\" {\n#endif\n\n" % (pr.uppercase_name, s, pr.uppercase_name, s, inc))
        if side == SERVER:
            self.p("struct wl_client;\nstruct wl_resource;\n\n")
        self.emit_mainpage_blurb()
        types = []
        for i in pr.interfaces:
            self.types_forward(i.requests, types)
            self.types_forward(i.events, types)
        for i in pr.interfaces:
            types.append(i.name)
        prev = None
        for t in sorted(types):
            if t == prev:
                continue
            self.p("struct %s;\n" % t)
            prev = t
        self.p("\n")
        for i in pr.interfaces:
            self.p("#ifndef %s_INTERFACE\n" % i.uppercase_name)
            self.p("#define %s_INTERFACE\n" % i.uppercase_name)
            self.p("/**\n * @page page_iface_%s %s\n" % (i.name, i.name))
            if i.description and i.description.text:
                self.p(" * @section page_iface_%s_desc Description\n" % i.name)
                self.format_text_to_comment(i.description.text, False)
            self.p(" * @section page_iface_%s_api API\n * See @ref iface_%s.\n */\n" % (i.name, i.name))
            self.p("/**\n * @defgroup iface_%s The %s interface\n" % (i.name, i.name))
            if i.description and i.description.text:
                self.format_text_to_comment(i.description.text, False)
            self.p(" */\n")
            self.p("extern const struct wl_interface %s_interface;\n" % i.name)
            self.p("#endif\n")
        self.p("\n")
        for i in pr.interfaces:
            self.emit_enumerations(i, side == SERVER)
            if side == SERVER:
                self.emit_structs(i.requests, i, side)
                self.emit_opcodes(i.events, i)
                self.emit_opcode_versions(i.events, i)
                self.emit_opcode_versions(i.requests, i)
                self.emit_event_wrappers(i.events, i)
            else:
                self.emit_structs(i.events, i, side)
                self.emit_opcodes(i.requests, i)
                self.emit_opcode_versions(i.events, i)
                self.emit_opcode_versions(i.requests, i)
                self.emit_stubs(i.requests, i)
        self.p("#ifdef  __cplusplus\n}\n#endif\n\n#endif\n")

    def emit_enum_header(self):
        pr = self.protocol
        self.p("/* Generated by %s %s */\n\n" % (PROGRAM_NAME, WAYLAND_VERSION))
        self.p("#ifndef %s_ENUM_PROTOCOL_H\n#define %s_ENUM_PROTOCOL_H\n\n#ifdef  __cplusplus\nextern \"C\" {\n#endif\n\n"
               % (pr.uppercase_name, pr.uppercase_name))
        for i in pr.interfaces:
            self.emit_enumerations(i, False)
        self.p("#ifdef  __cplusplus\n}\n#endif\n\n#endif\n")

    def emit_types(self, messages):
        pr = self.protocol
        for m in messages:
            if m.all_null:
                m.type_index = 0
                continue
            m.type_index = pr.null_run_length + pr.type_index
            pr.type_index += m.arg_count
            for a in m.args:
                if a.type in (NEW_ID, OBJECT) and a.interface_name:
                    self.p("\t&%s_interface,\n" % a.interface_name)
                else:
                    self.p("\tNULL,\n")

    def emit_messages(self, messages, i, suffix):
        if not messages:
            return
        self.p("static const struct wl_message %s_%s[] = {\n" % (i.name, suffix))
        letters = {INT: "i", UNSIGNED: "u", FIXED: "f", STRING: "s", OBJECT: "o", ARRAY: "a", FD: "h"}
        for m in messages:
            self.p("\t{ \"%s\", \"" % m.name)
            if m.since > 1:
                self.p("%d" % m.since)
            for a in m.args:
                if a.type in (STRING, OBJECT) and a.nullable:
                    self.p("?")
                if a.type == NEW_ID:
                    if a.interface_name is None:
                        self.p("su")
                    self.p("n")
                else:
                    self.p(letters[a.type])
            self.p("\", %s_types + %d },\n" % (self.protocol.name, m.type_index))
        self.p("};\n\n")

    def emit_code(self, public):
        pr = self.protocol
        self.p("/* Generated by %s %s */\n\n" % (PROGRAM_NAME, WAYLAND_VERSION))
        if pr.copyright:
            self.format_text_to_comment(pr.copyright, True)
        self.p("#include <stdbool.h>\n#include <stdlib.h>\n#include <stdint.h>\n#include \"wayland-util.h\"\n\n")
        if not public:
            vis = "WL_PRIVATE"
            self.p("#ifndef __has_attribute\n# define __has_attribute(x) 0  /* Compatibility with non-clang compilers. */\n#endif\n\n")
            self.p("#if (__has_attribute(visibility) || defined(__GNUC__) && __GNUC__ >= 4)\n"
                   "#define WL_PRIVATE __attribute__ ((visibility(\"hidden\")))\n#else\n#define WL_PRIVATE\n#endif\n\n")
        else:
            vis = "WL_EXPORT"
        types = []
        for i in pr.interfaces:
            self.types_forward(i.requests, types)
            self.types_forward(i.events, types)
        prev = None
        for t in sorted(types):
            if t == prev:
                continue
            self.p("extern const struct wl_interface %s_interface;\n" % t)
            prev = t
        self.p("\n")
        self.p("static const struct wl_interface *%s_types[] = {\n" % pr.name)
        for _ in range(pr.null_run_length):
            self.p("\tNULL,\n")
        for i in pr.interfaces:
            self.emit_types(i.requests)
            self.emit_types(i.events)
        self.p("};\n\n")
        for i in pr.interfaces:
            self.emit_messages(i.requests, i, "requests")
            self.emit_messages(i.events, i, "events")
            self.p("%s const struct wl_interface %s_interface = {\n\t\"%s\", %d,\n" % (vis, i.name, i.name, i.version))
            if i.requests:
                self.p("\t%d, %s_requests,\n" % (len(i.requests), i.name))
            else:
                self.p("\t0, NULL,\n")
            if i.events:
                self.p("\t%d, %s_events,\n" % (len(i.events), i.name))
            else:
                self.p("\t0, NULL,\n")
            self.p("};\n\n")


def usage(ret):
    sys.stderr.write("usage: %s [OPTION] [client-header|server-header|enum-header|private-code|public-code]"
                     " [input_file output_file]\n\n" % PROGRAM_NAME)
    sys.stderr.write("options:\n    -h,  --help                  display this help and exit.\n"
                     "    -v,  --version               print the wayland library version that\n"
                     "                                 the scanner was built against.\n"
                     "    -c,  --include-core-only     include the core version of the headers,\n"
                     "                                 that is e.g. wayland-client-core.h instead\n"
                     "                                 of wayland-client.h.\n"
                     "    -s,  --strict                exit immediately with an error if DTD\n"
                     "                                 verification fails.\n")
    sys.exit(ret)


def main(argv):
    longs = {"help": "h", "version": "v", "include-core-only": "c", "strict": "s"}
    flags, pos, bad, i = set(), [], False, 0
    # getopt_long style, options can sit anywhere and long ones can be cut short
    while i < len(argv):
        a = argv[i]
        i += 1
        if a == "--":
            pos += argv[i:]
            break
        if a.startswith("--"):
            hits = [k for k in longs if k.startswith(a[2:])] if a[2:] not in longs else [a[2:]]
            if len(hits) == 1:
                flags.add(longs[hits[0]])
            else:
                bad = True
        elif a.startswith("-") and len(a) > 1:
            for ch in a[1:]:
                if ch in "hvcs":
                    flags.add(ch)
                else:
                    bad = True
        else:
            pos.append(a)
    if "h" in flags:
        usage(0)
    if "v" in flags:
        sys.stderr.write("%s %s\n" % (PROGRAM_NAME, WAYLAND_VERSION))
        sys.exit(0)
    if len(pos) not in (1, 3) or bad:
        usage(1)
    modes = {"client-header", "server-header", "enum-header", "private-code", "public-code", "code"}
    if pos[0] == "help":
        usage(0)
    if pos[0] not in modes:
        usage(1)
    if len(pos) == 3:
        try:
            raw = open(pos[1], "rb").read()
        except OSError as e:
            sys.stderr.write("Could not open input file: %s\n" % e.strerror)
            sys.exit(1)
        try:
            out = open(pos[2], "wb")
        except OSError as e:
            sys.stderr.write("Could not open output file: %s\n" % e.strerror)
            sys.exit(1)
        filename = pos[1]
    else:
        raw, out, filename = sys.stdin.buffer.read(), sys.stdout.buffer, "<stdin>"
    sc = Scanner(filename)
    sc.protocol.core_headers = "c" in flags
    try:
        sc.parse(raw)
        mode = pos[0]
        if mode == "client-header":
            sc.emit_header(CLIENT)
        elif mode == "server-header":
            sc.emit_header(SERVER)
        elif mode == "enum-header":
            sc.emit_enum_header()
        elif mode == "private-code":
            sc.emit_code(False)
        else:
            if mode == "code":
                sys.stderr.write("Using \"code\" is deprecated - use private-code or public-code.\nSee the help page for details.\n")
            sc.emit_code(True)
    except Failed:
        sys.exit(1)
    out.write("".join(sc.out).encode("utf-8"))
    out.flush()


if __name__ == "__main__":
    main(sys.argv[1:])
