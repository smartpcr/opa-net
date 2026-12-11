# Differential policy (A6, PAR-LANG-09): a comprehension's `some x` shadows the rule x; a plain reference sees it.
package diff.scope

x := 1

ys := [x | some x in [2, 3]]

zs := [y | some y in [1]; y == x]
