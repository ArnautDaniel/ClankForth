\ money (basis/money): a decimal's text as whole cents, exactly; cents as text with thousands' commas
IN: test-money
USING: tester money ;

testing decimal>cents: SQL Server's money and decimals ("125.0000"), a sign, one digit after the point, none
T{ s" 1234.5000" decimal>cents  s" -12.5" decimal>cents  s" 7" decimal>cents -> 123450 true -1250 true 700 true }T
T{ s" .75" decimal>cents  s"  0.01 " decimal>cents  s" 3." decimal>cents -> 75 true 1 true 300 true }T
testing what is no whole number of cents, or no number: false - not rounded, not guessed
T{ s" 12.505" decimal>cents  s" 1,234.50" decimal>cents  s" $5" decimal>cents  s" " decimal>cents  s" 1.2.3" decimal>cents -> false false false false false }T
testing cents>text: commas between thousands, two digits after the point, a sign
: same ( s len a n -- flag )  s= ;
T{ 123450 cents>text s" 1,234.50" same  -5 cents>text s" -0.05" same  0 cents>text s" 0.00" same -> true true true }T
T{ 100000000 cents>text s" 1,000,000.00" same  99999 cents>text s" 999.99" same  -123456789 cents>text s" -1,234,567.89" same -> true true true }T
testing there and back
T{ s" 98765.4300" decimal>cents drop cents>text s" 98,765.43" same -> true }T

test-summary
