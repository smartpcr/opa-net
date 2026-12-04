# Differential policy (A6): Rego v1 `not` on the same input as v2_logic.rego (no `import rego.v2`).
package diff.v1not

default denied := false

denied if {
	not admin
}

admin if {
	input.roles[_] == "admin"
}

negated_missing if {
	not input.missing
}

negated_false if {
	not input.f
}
