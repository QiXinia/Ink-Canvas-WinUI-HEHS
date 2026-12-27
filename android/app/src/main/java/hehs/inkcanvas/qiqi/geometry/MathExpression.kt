package hehs.inkcanvas.qiqi.geometry

import java.text.Normalizer
import java.util.Locale
import kotlin.math.*

/**
 * Bounded expression language for the three-platform plot vectors. Input can only
 * produce arithmetic instructions, constants and the six numeric variables.
 */
internal class MathExpression private constructor(
    private val program: List<Instruction>, val variables: List<String>
) {
    private enum class Op {
        VALUE, X, Y, T, A, B, C, PLUS, MINUS, TIMES, DIVIDE, POWER, NEGATE,
        SIN, COS, TAN, ASIN, ACOS, ATAN, SINH, COSH, TANH, SQRT, ABS, EXP,
        LN, LOG, FLOOR, CEIL, ROUND, MIN, MAX, ATAN2
    }
    private data class Instruction(val op: Op, val constant: Double = 0.0)

    /** A sampler owns its evaluator and reuses the stack for every sample. */
    inner class Evaluator {
        private val stack = DoubleArray(program.size)
        fun value(x: Double, y: Double, t: Double, a: Double, b: Double, c: Double): Double {
            var top = -1
            for (i in program.indices) {
                val op = program[i].op
                when (op) {
                    Op.VALUE -> stack[++top] = program[i].constant
                    Op.X -> stack[++top] = x
                    Op.Y -> stack[++top] = y
                    Op.T -> stack[++top] = t
                    Op.A -> stack[++top] = a
                    Op.B -> stack[++top] = b
                    Op.C -> stack[++top] = c
                    Op.PLUS -> { top--; stack[top] += stack[top + 1] }
                    Op.MINUS -> { top--; stack[top] -= stack[top + 1] }
                    Op.TIMES -> { top--; stack[top] *= stack[top + 1] }
                    Op.DIVIDE -> { top--; stack[top] /= stack[top + 1] }
                    Op.POWER -> { top--; stack[top] = stack[top].pow(stack[top + 1]) }
                    Op.MIN -> { top--; stack[top] = min(stack[top], stack[top + 1]) }
                    Op.MAX -> { top--; stack[top] = max(stack[top], stack[top + 1]) }
                    Op.ATAN2 -> { top--; stack[top] = atan2(stack[top], stack[top + 1]) }
                    Op.NEGATE -> stack[top] = -stack[top]
                    Op.SIN -> stack[top] = sin(stack[top])
                    Op.COS -> stack[top] = cos(stack[top])
                    Op.TAN -> stack[top] = tan(stack[top])
                    Op.ASIN -> stack[top] = asin(stack[top])
                    Op.ACOS -> stack[top] = acos(stack[top])
                    Op.ATAN -> stack[top] = atan(stack[top])
                    Op.SINH -> stack[top] = sinh(stack[top])
                    Op.COSH -> stack[top] = cosh(stack[top])
                    Op.TANH -> stack[top] = tanh(stack[top])
                    Op.SQRT -> stack[top] = sqrt(stack[top])
                    Op.ABS -> stack[top] = abs(stack[top])
                    Op.EXP -> stack[top] = exp(stack[top])
                    Op.LN -> stack[top] = ln(stack[top])
                    Op.LOG -> stack[top] = log10(stack[top])
                    Op.FLOOR -> stack[top] = floor(stack[top])
                    Op.CEIL -> stack[top] = ceil(stack[top])
                    Op.ROUND -> stack[top] = floor(stack[top] + .5)
                }
            }
            return stack[0]
        }
    }

    private class Parser(private val text: String) {
        private var offset = 0
        private var depth = 0
        private val variables = linkedSetOf<String>()
        private val ops = ArrayList<Instruction>()
        private fun current(): Char = text.getOrNull(offset) ?: '\u0000'
        private fun spaces() { while (current().isWhitespace() || current() == '\uFEFF') offset++ }
        private fun take(ch: Char): Boolean {
            spaces()
            if (current() != ch) return false
            offset++
            return true
        }
        private fun expect(ch: Char) { require(take(ch)) { "Missing " + ch } }
        private fun emit(op: Op, value: Double = 0.0) {
            require(ops.size < 512) { "Expression budget" }
            ops.add(Instruction(op, value))
        }
        private fun enter() { require(++depth <= 48) { "Expression depth" } }

        fun parse(): MathExpression {
            sum()
            spaces()
            require(offset == text.length) { "Unexpected expression token" }
            return MathExpression(ops, variables.toList())
        }

        private fun sum() {
            enter()
            product()
            while (true) {
                val op = when {
                    take('+') -> Op.PLUS
                    take('-') -> Op.MINUS
                    else -> break
                }
                product()
                emit(op)
            }
            depth--
        }

        private fun product() {
            unary()
            while (true) {
                val op = when {
                    take('*') -> Op.TIMES
                    take('/') -> Op.DIVIDE
                    current() == '(' || current() in 'a'..'z' || current() in '0'..'9' || current() == '.' -> Op.TIMES
                    else -> break
                }
                unary()
                emit(op)
            }
        }

        private fun unary() {
            enter()
            when {
                take('-') -> { unary(); emit(Op.NEGATE) }
                take('+') -> unary()
                else -> {
                    primary()
                    if (take('^')) { unary(); emit(Op.POWER) }
                }
            }
            depth--
        }

        private fun primary() {
            if (take('(')) { sum(); expect(')'); return }
            val start = offset
            if (current() in '0'..'9' || current() == '.') {
                while (current() in '0'..'9' || current() == '.') offset++
                if (current() == 'e') {
                    var next = offset + 1
                    if (text.getOrNull(next) == '+' || text.getOrNull(next) == '-') next++
                    if (text.getOrNull(next)?.isDigit() == true) {
                        offset = next
                        while (current() in '0'..'9') offset++
                    }
                }
                val number = text.substring(start, offset).toDouble()
                require(number.isFinite())
                emit(Op.VALUE, number)
                return
            }
            require(current() in 'a'..'z') { "Expected a number, variable or function" }
            while (current() in 'a'..'z' || current() in '0'..'9') offset++
            val name = text.substring(start, offset)
            if (name == "pi" || name == "e") {
                emit(Op.VALUE, if (name == "pi") PI else E)
                return
            }
            if (name.all { it in "xytabc" }) {
                for ((i, letter) in name.withIndex()) {
                    variables += letter.toString()
                    emit(Op.valueOf(letter.uppercaseChar().toString()))
                    if (i > 0) emit(Op.TIMES)
                }
                return
            }
            val fn = functions[name] ?: throw IllegalArgumentException("Unknown function")
            expect('(')
            sum()
            if (fn == Op.MIN || fn == Op.MAX || fn == Op.ATAN2 || fn == Op.POWER) {
                expect(',')
                sum()
            }
            expect(')')
            emit(fn)
        }
    }

    companion object {
        private val functions = Op.entries.filter { it >= Op.SIN }.associateBy { it.name.lowercase(Locale.ROOT) } +
            mapOf("log10" to Op.LOG, "pow" to Op.POWER)

        fun normalize(text: String) = Normalizer.normalize(
            text.replace("²", "^2").replace("³", "^3").replace("⁴", "^4"), Normalizer.Form.NFKC
        ).lowercase(Locale.ROOT).replace('−', '-').replace('–', '-').replace('×', '*').replace('·', '*')
            .replace('÷', '/').replace("π", "pi").replace("θ", "t")

        fun compile(text: String): MathExpression {
            require(text.isNotBlank() && text.length <= 4096)
            return Parser(normalize(text)).parse()
        }
    }
}
