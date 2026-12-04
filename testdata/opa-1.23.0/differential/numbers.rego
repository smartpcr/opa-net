# Differential policy (A6): numbers beyond float64 range and precision.
package diff.numbers

big_int := 123456789012345678901234567890

big_sum := big_int + 1

big_product := big_int * 1000

beyond_float64 := 1e400

beyond_float64_negative := -1e400

past_2_53 := 9007199254740993

past_2_53_equal_neighbor := past_2_53 == 9007199254740992

point_sum := 0.1 + 0.2

point_sum_equals := (0.1 + 0.2) == 0.3

parsed_big := to_number("123456789012345678901234567890")

big_compare := 123456789012345678901234567891 > big_int

big_mod := big_int % 7

big_div := big_int / 10

int_div := 7 / 2

round_big := round(12345678901234567890.5)

sum_mixed := sum([big_int, 1, 0.5])
