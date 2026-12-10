// SPDX-License-Identifier: GPL-3.0-only
// Finds ViewModel declarations in C# source text for designer.revealSymbol (docs/PROTOCOL.md
// section 8). Rider's frontend has no C# PSI (that lives in the ReSharper backend), so this is
// a small declaration scanner, not a parser: it knows namespaces, type declarations and the
// names their members declare, and skips comments, strings and method bodies.
package dev.mauidesigner.rider.editor

object SymbolLocator {

    /** A type a file declares: its [name] as C# source writes it (`Ns.Outer.Inner`), where that name is, and where its members' names are. */
    data class TypeDeclaration(val name: String, val offset: Int, val members: Map<String, Int>)

    /**
     * Where [files] declare the first of [members] that one of them declares in [typeName]
     * (partial types span files), else the type itself: the file and the offset of the name.
     * Null if no file declares the type.
     */
    fun <F> locate(files: List<Pair<F, CharSequence>>, typeName: String, members: List<String>): Pair<F, Int>? {
        val declared = files.map { (file, text) -> file to declarations(text).filter { it.name == typeName } }
        for (member in members) {
            for ((file, types) in declared) {
                types.firstNotNullOfOrNull { it.members[member] }?.let { return file to it }
            }
        }
        return declared.firstNotNullOfOrNull { (file, types) -> types.firstOrNull()?.let { file to it.offset } }
    }

    /** Every type [text] declares, nested ones included, in source order. */
    fun declarations(text: CharSequence): List<TypeDeclaration> {
        val found = ArrayList<MutableType>()
        val scopes = ArrayList<Scope>()
        var fileNamespace: String? = null
        val header = ArrayList<Token>()

        fun qualifiedName(name: String): String =
            (listOfNotNull(fileNamespace) + scopes.mapNotNull { it.name } + name).joinToString(".")

        fun declare(type: Token): MutableType =
            MutableType(qualifiedName(type.text), type.offset).also { found += it }

        fun addMembers(names: List<Token>) {
            val type = scopes.lastOrNull()?.type ?: return
            names.forEach { type.members.putIfAbsent(it.text, it.offset) }
        }

        for (token in tokens(text)) {
            val inBody = scopes.lastOrNull()?.let { it.name == null } ?: false
            when (token.text) {
                "{" -> {
                    if (!inBody) {
                        val namespace = namespaceName(header)
                        val type = if (namespace == null) typeName(header) else null
                        when {
                            namespace != null -> scopes += Scope(namespace, null)
                            type != null -> scopes += declare(type).let { Scope(type.text, it) }
                            else -> {
                                addMembers(memberNames(header))
                                scopes += Scope(null, null)
                            }
                        }
                    } else {
                        scopes += Scope(null, null)
                    }
                    header.clear()
                }
                "}" -> {
                    scopes.removeLastOrNull()
                    header.clear()
                }
                ";" -> {
                    if (!inBody) {
                        val namespace = namespaceName(header)
                        val type = if (namespace == null) typeName(header) else null
                        when {
                            namespace != null -> if (scopes.isEmpty()) fileNamespace = namespace
                            type != null -> declare(type)
                            else -> addMembers(memberNames(header))
                        }
                    }
                    header.clear()
                }
                else -> if (!inBody) header += token
            }
        }
        return found.map { TypeDeclaration(it.name, it.offset, it.members) }
    }

    // ---- Declarations ---------------------------------------------------------------

    private class MutableType(val name: String, val offset: Int) {
        val members = LinkedHashMap<String, Int>()
    }

    /** A namespace or type (with its [name]) or any other braces (method bodies, initializers: no name). */
    private class Scope(val name: String?, val type: MutableType?)

    private val typeKeywords = setOf("class", "struct", "interface", "record", "enum")

    private fun namespaceName(header: List<Token>): String? {
        val tokens = withoutAttributes(header)
        if (tokens.firstOrNull()?.isKeyword("namespace") != true) return null
        return tokens.drop(1).joinToString("") { it.text }.takeIf { it.isNotEmpty() }
    }

    /** The name of the type [header] declares, if it declares one. */
    private fun typeName(header: List<Token>): Token? {
        val tokens = withoutAttributes(header)
        for ((index, token) in tokens.withIndex()) {
            if (token.text in setOf("(", "=", "=>", ":") || token.isKeyword("where")) return null
            if (!typeKeywords.any(token::isKeyword)) continue
            var next = index + 1
            if (token.isKeyword("record") && tokens.getOrNull(next)?.let { it.isKeyword("class") || it.isKeyword("struct") } == true) next++
            return tokens.getOrNull(next)?.takeIf { it.isIdentifier }
        }
        return null
    }

    /**
     * The names a member [header] declares: a method's (or constructor's) name before its
     * parameter list, else a property's, event's or field's name(s) before `{`, `=>`, `=`, `;` or `,`.
     */
    private fun memberNames(header: List<Token>): List<Token> {
        val tokens = withoutAttributes(header).let { all ->
            // What follows a declaration's name and parameters: initializers, bodies, base calls, constraints.
            var depth = 0
            val end = all.indexOfFirst { token ->
                depth += token.depthChange()
                depth == 0 && (token.text in setOf("=", "=>", ":") || token.isKeyword("where"))
            }
            if (end < 0) all else all.subList(0, end)
        }
        var depth = 0
        for ((index, token) in tokens.withIndex()) {
            if (token.text == "(" && depth == 0) {
                var name = index - 1
                if (tokens.getOrNull(name)?.text == ">") name = matchingOpen(tokens, name) - 1
                val candidate = tokens.getOrNull(name)
                if (candidate != null && candidate.isIdentifier && !candidate.isReserved) return listOf(candidate)
            }
            depth += token.depthChange()
        }
        val names = ArrayList<Token>()
        depth = 0
        for ((index, token) in tokens.withIndex()) {
            if (token.text == "," && depth == 0) tokens.getOrNull(index - 1)?.let { if (it.isIdentifier && !it.isReserved) names += it }
            depth += token.depthChange()
        }
        tokens.lastOrNull()?.let { if (it.isIdentifier && !it.isReserved) names += it }
        return names
    }

    /** The index of the `<` that the `>` at [close] closes, or [close] + 1 if there is none. */
    private fun matchingOpen(tokens: List<Token>, close: Int): Int {
        var depth = 0
        for (index in close downTo 0) {
            when (tokens[index].text) {
                ">" -> depth++
                "<" -> if (--depth == 0) return index
            }
        }
        return close + 1
    }

    private fun withoutAttributes(header: List<Token>): List<Token> {
        var start = 0
        while (header.getOrNull(start)?.text == "[") {
            var depth = 0
            var index = start
            while (index < header.size) {
                depth += header[index].depthChange()
                index++
                if (depth == 0) break
            }
            start = index
        }
        return header.subList(start.coerceAtMost(header.size), header.size)
    }

    private fun Token.depthChange(): Int = when (text) {
        "(", "[", "<" -> 1
        ")", "]", ">" -> -1
        else -> 0
    }

    // ---- Tokens -------------------------------------------------------------------

    /** An identifier (without a verbatim `@`) or punctuation; `::`, `=>` and two-character comparisons are one token. */
    private class Token(val text: String, val offset: Int, val isIdentifier: Boolean, private val verbatim: Boolean) {
        fun isKeyword(keyword: String) = isIdentifier && !verbatim && text == keyword
        val isReserved: Boolean get() = isIdentifier && !verbatim && text in reserved
    }

    private val reserved = setOf(
        "abstract", "as", "async", "base", "bool", "byte", "char", "checked", "class", "const", "decimal",
        "default", "delegate", "double", "dynamic", "enum", "event", "explicit", "extern", "false", "file",
        "fixed", "float", "implicit", "in", "int", "interface", "internal", "is", "long", "namespace", "new",
        "nint", "nuint", "null", "object", "operator", "out", "override", "params", "partial", "private",
        "protected", "public", "readonly", "record", "ref", "required", "sbyte", "scoped", "sealed", "short",
        "static", "string", "struct", "this", "true", "typeof", "uint", "ulong", "unchecked", "unsafe",
        "ushort", "using", "virtual", "void", "volatile", "where",
    )

    private val twoCharacterTokens = setOf("::", "=>", "==", "!=", "<=", ">=")

    private fun tokens(text: CharSequence): List<Token> {
        val tokens = ArrayList<Token>()
        val n = text.length
        var i = 0
        var lineStart = true
        while (i < n) {
            val c = text[i]
            when {
                c == '\n' -> {
                    lineStart = true
                    i++
                }
                c.isWhitespace() -> i++
                c == '#' && lineStart -> i = lineEnd(text, i) // preprocessor directive
                c == '/' && text.at(i + 1) == '/' -> i = lineEnd(text, i)
                c == '/' && text.at(i + 1) == '*' -> i = indexOf(text, "*/", i + 2)?.plus(2) ?: n
                else -> {
                    lineStart = false
                    val literalEnd = literalEnd(text, i)
                    when {
                        literalEnd != null -> i = literalEnd
                        c == '@' && text.at(i + 1).isIdentifierStart() -> {
                            val end = identifierEnd(text, i + 1)
                            tokens += Token(text.substring(i + 1, end), i + 1, isIdentifier = true, verbatim = true)
                            i = end
                        }
                        c.isIdentifierStart() -> {
                            val end = identifierEnd(text, i)
                            tokens += Token(text.substring(i, end), i, isIdentifier = true, verbatim = false)
                            i = end
                        }
                        c.isDigit() -> {
                            i++
                            while (i < n && (text[i].isLetterOrDigit() || text[i] == '_' || (text[i] == '.' && text.at(i + 1).isDigit()))) i++
                        }
                        i + 1 < n && text.substring(i, i + 2) in twoCharacterTokens -> {
                            tokens += Token(text.substring(i, i + 2), i, isIdentifier = false, verbatim = false)
                            i += 2
                        }
                        else -> {
                            tokens += Token(c.toString(), i, isIdentifier = false, verbatim = false)
                            i++
                        }
                    }
                }
            }
        }
        return tokens
    }

    /** If a string or character literal starts at [start], the index after it. */
    private fun literalEnd(text: CharSequence, start: Int): Int? {
        val n = text.length
        if (text[start] == '\'') return charEnd(text, start)
        var i = start
        var dollars = 0
        var verbatim = false
        while (i < n && (text[i] == '$' || text[i] == '@')) {
            if (text[i] == '$') dollars++ else verbatim = true
            i++
        }
        if (text.at(i) != '"') return null
        var quotes = 0
        while (text.at(i + quotes) == '"') quotes++
        if (quotes == 2) return i + 2 // ""
        if (quotes >= 3) {
            // Raw string literal: ends at the next run of as many quotes.
            val closing = "\"".repeat(quotes)
            return indexOf(text, closing, i + quotes)?.plus(quotes) ?: n
        }
        i++
        while (i < n) {
            val c = text[i]
            when {
                c == '"' && verbatim && text.at(i + 1) == '"' -> i += 2
                c == '"' -> return i + 1
                c == '\\' && !verbatim -> i += 2
                c == '\n' && !verbatim -> return i
                c == '{' && dollars > 0 && text.at(i + 1) == '{' -> i += 2
                c == '{' && dollars > 0 -> i = holeEnd(text, i)
                else -> i++
            }
        }
        return n
    }

    /** The index after the interpolation hole that starts with the `{` at [start]. */
    private fun holeEnd(text: CharSequence, start: Int): Int {
        var depth = 0
        var i = start
        while (i < text.length) {
            val literal = if (i > start) literalEnd(text, i) else null
            if (literal != null) {
                i = literal
                continue
            }
            when (text[i]) {
                '{' -> depth++
                '}' -> if (--depth == 0) return i + 1
            }
            i++
        }
        return text.length
    }

    private fun charEnd(text: CharSequence, start: Int): Int {
        var i = start + 1
        while (i < text.length) {
            when (text[i]) {
                '\\' -> i += 2
                '\'' -> return i + 1
                '\n' -> return i
                else -> i++
            }
        }
        return text.length
    }

    private fun lineEnd(text: CharSequence, start: Int): Int = indexOf(text, "\n", start) ?: text.length

    private fun indexOf(text: CharSequence, what: String, from: Int): Int? =
        text.indexOf(what, from).takeIf { it >= 0 }

    private fun identifierEnd(text: CharSequence, start: Int): Int {
        var i = start
        while (i < text.length && (text[i].isLetterOrDigit() || text[i] == '_')) i++
        return i
    }

    private fun CharSequence.at(index: Int): Char = if (index in indices) this[index] else '\u0000'

    private fun Char.isIdentifierStart() = isLetter() || this == '_'
}
