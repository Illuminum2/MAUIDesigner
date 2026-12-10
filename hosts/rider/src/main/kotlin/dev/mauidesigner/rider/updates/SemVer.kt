// SPDX-License-Identifier: GPL-3.0-only
package dev.mauidesigner.rider.updates

/**
 * A Semantic Versioning 2.0 version (`1.2.3`, `1.2.3-beta.1`, `1.2.3+build`), ordered as the
 * specification says: build metadata is ignored, a pre-release is lower than its release, and
 * pre-release identifiers compare numerically when both are numbers, else as ASCII text, with
 * numeric ones lower and a shorter list lower when it is a prefix of the other.
 */
class SemVer private constructor(
    val major: Long,
    val minor: Long,
    val patch: Long,
    val preRelease: List<String>,
    private val text: String,
) : Comparable<SemVer> {

    val isPreRelease: Boolean get() = preRelease.isNotEmpty()

    /** `0.0.0-dev`: a local or CI build without a release tag, which never takes part in updates (docs/RELEASES.md). */
    val isDevelopmentBuild: Boolean get() = major == 0L && minor == 0L && patch == 0L

    override fun compareTo(other: SemVer): Int {
        compareValues(major, other.major).let { if (it != 0) return it }
        compareValues(minor, other.minor).let { if (it != 0) return it }
        compareValues(patch, other.patch).let { if (it != 0) return it }
        if (preRelease.isEmpty() || other.preRelease.isEmpty()) {
            return compareValues(other.preRelease.size, preRelease.size).coerceIn(-1, 1)
        }
        for ((mine, theirs) in preRelease.zip(other.preRelease)) {
            val a = mine.toLongOrNull()
            val b = theirs.toLongOrNull()
            val order = when {
                a != null && b != null -> compareValues(a, b)
                a != null -> -1
                b != null -> 1
                else -> mine.compareTo(theirs)
            }
            if (order != 0) return order
        }
        return compareValues(preRelease.size, other.preRelease.size)
    }

    override fun equals(other: Any?): Boolean = other is SemVer && compareTo(other) == 0

    override fun hashCode(): Int = listOf(major, minor, patch, preRelease).hashCode()

    /** The version as written, without a leading `v`. */
    override fun toString(): String = text

    companion object {
        private val PATTERN = Regex(
            "^(0|[1-9]\\d*)\\.(0|[1-9]\\d*)\\.(0|[1-9]\\d*)" +
                "(?:-((?:0|[1-9]\\d*|\\d*[A-Za-z-][0-9A-Za-z-]*)(?:\\.(?:0|[1-9]\\d*|\\d*[A-Za-z-][0-9A-Za-z-]*))*))?" +
                "(?:\\+([0-9A-Za-z-]+(?:\\.[0-9A-Za-z-]+)*))?$",
        )

        /** Parses `1.2.3`, `v1.2.3-beta.1` and the like; null for anything else. */
        fun parse(value: String?): SemVer? {
            val text = value?.trim()?.removePrefix("v") ?: return null
            val match = PATTERN.matchEntire(text) ?: return null
            val (major, minor, patch, pre) = match.destructured
            return SemVer(
                major.toLongOrNull() ?: return null,
                minor.toLongOrNull() ?: return null,
                patch.toLongOrNull() ?: return null,
                if (pre.isEmpty()) emptyList() else pre.split('.'),
                text,
            )
        }
    }
}
