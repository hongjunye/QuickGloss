"""Synthetic regression inputs, separate from the paired publication corpus.

PMC00000 is a reserved non-publication sentinel for the internal case reader.
The examples are invented to test notation and word sense and are not study results.
"""


sentences = (
    "Safety and quality of life in a phase 1/2 trial of a wearable monitor",
    "A phase 2 study of sleep support for adults with chronic pain",
    "Patient-reported outcomes in a randomised phase 3 study",
    "Results of the phase 2/3 BRIDGE trial in adults aged 65 years or older",
    "In this phase 1 trial, 1 of 12 participants reported transient discomfort.",
    "In phase 2/3, the difference was 1.6 points (95% CI −0.3 to 3.5), not 1.6%.",
    "The phase 3 trial did not show a significant reduction in the median waiting time.",
    "This phase 4 cohort study was observational and cannot establish causality.",
    "Phase 1 of the railway project and phase 2 of the renovation may overlap.",
    "The phase 1/2 label is an internal design code, not a clinical trial phase.",
    "Figure 3. Estimated annual incidence per 100 000 residents, 2011 to 2022.",
    "Age-adjusted rate per 10,000 person-years and corresponding 95% confidence interval",
    "Table S4. Reported events per 1 000 000 person-years, by year of diagnosis.",
    "There were 782 hospital visits per 100,000 adults and 156 per 100,000 children.",
    "From 2019 to 2023, admissions decreased from 17.1 to 13.6 per 10 000 population.",
    "The rate was 3.2 per 1,000 in December, compared with 3.1 per 1,000 in June.",
    "The median was 47.2, and the mean was 51.8 per 100 000 participants.",
    "The two cohorts included 12 345 and 23 456 respondents, respectively.",
    "During follow-up, 17 of 895 participants (1.9%) moved away; 878 remained.",
    "Over 1,500 people visited the museum, out of a total population of 19,000.",
    "In the first phase, 2 groups were compared; in the second, 3 were compared.",
    "Phase 2a, phase 2b, and phase 3 trials enrolled separate cohorts.",
    "Only phase II was double-blind. Neither phase I nor phase III had a placebo group.",
    "Figure S1. Calendar years 2022 and 2023, with event rates per 1,000 residents.",
)


def controls():
    for i, text in enumerate(sentences, 1):
        title = not text.endswith(".")
        caption = text.startswith(("Figure", "Table"))
        role = "title" if title else "figure" if caption else "numeric"
        yield dict(id=f"PMC00000-synthetic-{i:02}", group="synthetic", index=i, kind="synthetic",
                   role=role, selected="synthetic", reference=role, ordinal=0, page=1, line=0,
                   source=text, heading=title, figure=caption, near=[text], position=0, style=2, excerpt=False)

validation = (
    "Phase 3 SPRING trial of pain management after knee replacement",
    "Findings of a phase 2a clinical study in 32 volunteers",
    "Quality-of-life scores in phase 2b/3 of the REACH study",
    "Figure 4. Recruitment in the phase 1/2 IDEA study, by region.",
    "No severe events were observed in the two phase 1 trials.",
    "The phase 2 cohort was not followed for more than 8 months.",
    "In phase 3, patients were not required to attend in person.",
    "The four stages included phase 1 of a transport project and phase 2 of its evaluation.",
    "Phase 2 of the lunar cycle is shown in Figure 5, along with phase 3.",
    "Annual hip fracture rates per 100,000 residents aged 70 or older",
    "Hospital admissions fell from 232 to 198 per 10 000 residents (P = 0.08).",
    "Mortality was 15 per 100,000 adults, compared with 9 per 100,000 adults in 2017.",
    "The rate was 41 per 10,000 person-years in 2016 and 60 per 10,000 person-years in 2023.",
    "Table 5. New referrals per 1,000 participants (95% CI) at 6 and 12 months.",
    "The adjusted mean was 16.3 days. In-hospital mortality was 27 per 1 000 admissions.",
    "Visits increased by 3.1% but remained below 7 per 1,000 residents per day.",
    "Outpatient visits per 100000 adults did not change between 2006 and 2009.",
    "The two surveys included 34 915 and 38 481 participants, respectively.",
    "The median age was 62 years, with an interquartile range of 51 to 67 years.",
    "Figure 2. Estimated age-standardised risk in 2021 by sex, expressed per 100 000.",
)


def holdout():
    for i, text in enumerate(validation, 1):
        title = not text.endswith(".")
        caption = text.startswith(("Figure", "Table"))
        role = "title" if title else "figure" if caption else "numeric"
        yield dict(id=f"PMC00000-validation-{i:02}", group="synthetic", index=i, kind="synthetic",
                   role=role, selected="validation", reference=role, ordinal=0, page=1, line=0,
                   source=text, heading=title, figure=caption, near=[text], position=0, style=2, excerpt=False)


# Alternate roles deliberately. Replacing "for" or "fair" globally would
# turn a real access permission into observed data, or an invitation to
# criticism into an assertion about a referee. The last four per group
# are reserved for a separate check after choosing a prompt.
sense = {
    "data": (
        "At discharge, follow-up data were available for 96 of the 137 patients.",
        "Blood pressure measurements were available for 38 of 50 participants at week 4.",
        "At baseline, records were available for only 6 of the 11 hospitals.",
        "No information on readmissions was available for 17 children.",
        "Outcome data were available for 83% of patients and for 7 of 10 study centres.",
        "The patient portal makes the results available to patients as soon as they are signed.",
        "An anonymised data set is available for researchers to download.",
        "A free bus was available for all 31 participants.",
        "At 6 months, complete symptom scores were available for 51 of the 92 adults.",
        "Data were not available for 4 of the 26 schools in this survey.",
        "Medication records were available for 210 patients but for only 2 of the 5 clinics.",
        "Access to the visit summaries was available to 46 participants on request.",
    ),
    "count": (
        "She submitted a claim for the cost of three missed flights.",
        "My employer paid for two nights at the hotel.",
        "He asked for a refund for all four train tickets.",
        "We submitted one application for reimbursement of five taxi fares.",
        "The travel office received two claims for a single overnight stay.",
        "The parents filed a joint claim for the cost of six therapy sessions.",
        "Our invoice includes the price of two return tickets.",
        "The judge rejected three separate claims for the same repair.",
        "The passenger requested a refund of the cost of seven cancelled trips.",
        "My colleague filed a claim for two nights in a guest house.",
        "They submitted four bills for one repair.",
        "We received one receipt for the cost of three meals.",
    ),
    "fair": (
        "The referee did a good job. We lost, but it was a fair game.",
        "They beat us in a fair contest, and we shook hands afterwards.",
        "Both teams played by the rules. It was a fair match.",
        "I hope both sides get a fair chance to qualify.",
        "His public statements are fair game for criticism.",
        "The children spent the afternoon playing games at the county fair.",
        "Fair enough, I see your point now.",
        "The home side lost despite a fair decision by the referee.",
        "It was a fair game of chess, even though I lost in twelve moves.",
        "No one cheated. The final was fair and the better team won.",
        "She paid a fair price for the second-hand bike.",
        "The candidate's record is fair game, but his family is not.",
    ),
    "take": (
        "That take on the election aged like milk. The results came out the very next day.",
        "Your take on the movie is different from mine, but I get it.",
        "My hot take is that the sequel is actually funnier.",
        "His prediction aged badly. The price doubled within a week.",
        "The director decided to use the second take of the scene.",
        "Can you take a look at my draft when you get a minute?",
        "Her take on the budget was spot on. Mine aged like milk.",
        "That comment didn't age well, did it?",
        "What is your take on last night's debate?",
        "His take on the final score aged like milk before half-time.",
        "We got the whole interview in a single take.",
        "I take it you will be joining us for dinner.",
    ),
}


def senses(check=False):
    for key, phrases in sense.items():
        for i, text in enumerate(phrases, 1):
            if (i > 8) != check:
                continue
            role = "numeric" if any(c.isdigit() for c in text) else "body"
            yield dict(id=f"PMC00000-{key}-{i:02}", group=key, index=i, kind="synthetic",
                       role=role, selected="check" if check else "development", reference=role,
                       ordinal=0, page=1, line=0, source=text, heading=False, figure=False,
                       near=[text], position=0, style=2, excerpt=False)




# Unseen phrasings with underspecified subjects, light irony, and genuine
# literal uses of similar words. No identifier or health data is involved.
tone = (
    "That forecast was optimistic, to put it mildly.",
    "In hindsight, the joke landed better than the policy.",
    "Great, another meeting that could have been an email.",
    "The plan sounded good on paper. In practice it fell apart.",
    "That verdict has not stood the test of time.",
    "Somehow, the most careful explanation made things less clear.",
    "The room went quiet. So much for a warm welcome.",
    "Apparently, silence now counts as an answer.",
    "That was a bold call, and it paid off.",
    "A decent idea, but the timing could hardly have been worse.",
    "I gave the new design a shot, but it never grew on me.",
    "The crowd gave the drummer a hard time, in good fun.",
    "This opinion was unpopular at the time. It turned out to be right.",
    "People are free to disagree. That does not make the criticism personal.",
    "The tickets were refundable, but no refund was requested.",
    "That proposal came from the board, although the staff got the blame.",
    "No one claimed the box by the door.",
    "After the race, everyone agreed that the judges had been even-handed.",
    "The release was postponed. It was hardly a surprise.",
    "I thought the ending was a bit much, but the rest was lovely.",
    "Her first impression of the place was nothing like mine.",
    "The camera operator asked for another shot from the doorway.",
    "Their explanation raised more questions than it answered.",
    "The decision was described as temporary. It still stands.",
)


def dialogue():
    for i, text in enumerate(tone, 1):
        yield dict(id=f"PMC00000-dialogue-{i:02}", group="dialogue", index=i, kind="synthetic",
                   role="body", selected="check", reference="body", ordinal=0, page=1, line=0,
                   source=text, heading=False, figure=False, near=[text], position=0, style=2, excerpt=False)



# Single and repeated denominators, completion, and ordinal controls.
counts = (
    "A baseline reading was available for 18 of the 27 participants.",
    "The survey included 290 children, but follow-up data were available for 7 of the 12 schools.",
    "Of 45 patients eligible for the analysis, 8 had no records at the final visit.",
    "After 9 months, 13 of 22 patients were back at work.",
    "Two reviewers agreed on 137 of the 201 records (68.2%).",
    "Only 9 out of the 13 clinics supplied data for the whole year.",
    "No subsequent visits were recorded for 6 of 92 adults (6.5%).",
    "The analysis included 8 of the 9 clinics and 16 of the 32 practices.",
    "The median was computed for 77 of the 84 respondents, not all 84.",
    "The result was unclear for 5 of 86 participants, including 2 in the control group.",
    "Paired questionnaires were available for 155 of 172 patients at 6 months.",
    "Data were available for 8 of 12 centres at baseline and 7 of 12 centres at follow-up.",
    "Figure 3. At 1 year, 23 of the 27 respondents reported no change.",
    "Among 346 patients, 21 of 83 who were invited did not reply.",
    "Injuries occurred in 0 of 9 matches, compared with 4 of the previous 12 matches.",
    "Table 2. A total of 30 of the 37 sites provided at least 2 observations.",
    "At 3 months the survey was complete for 9 of 13 children and 11 of 16 adults.",
    "Measurements for 1 of the 3 groups were below the minimum reporting threshold.",
    "We used records for 144 people from 3 of the 6 hospitals surveyed in 2014.",
    "By day 28, 14 of 60 patients (23.3%) had withdrawn from the study.",
    "Table 4. Of 12 clinics contacted, just 2 out of 12 responded.",
    "Anonymous records were made available to 28 of the 46 participants who requested them.",
    "A summary of records is provided on page 3 of 24.",
    "The patient completed step 2 of the 6-step application.",
    "The report on patients appeared in volume 3 of 4.",
    "At month 3 of the 6-month study, 43 records were complete.",
    "The average was 2.5 of 4 available points, based on 12 observations.",
    "The price was $8.75 per person for 2 of the 5 events.",
    "In phase 2 of a 3-phase trial, 6 of 10 patients were assessed.",
    "Figure 1 of 5 shows the first 18 survey responses.",
    "The charts are listed as item 7 of 12 on the form.",
    "Results for a sample of 1,725 patients are reported in Table 3.",
    "At discharge, measurements were available for 112 of the 125 participants.",
    "Clinical information was missing for 36 out of 411 adults.",
    "Data from 2016 were available for 183 women, but only 5 of the 14 study sites.",
    "Evidence was sufficient for 15 of the 18 reviews (83.3%).",
    "A reply was received from just 1 of 9 practices and 5 of 29 patients.",
    "At week 8, 3 of 24 survey respondents reported improvement.",
    "The patient records covered 6 of the 13 regions and were available to 4 researchers.",
    "Only 8 of 24 sites supplied data on each of the 3 visits.",
    "Of 28 records, information on sex was present in 17 out of the 28.",
    "The clinic was visited by 2 of the 5 reviewers, and neither raised a concern.",
    "According to the report, 74 of 86 cases were resolved before day 10.",
    "We approved 2 of the 9 requests to access data records for 48 patients.",
    "The 5th edition appeared in volume 2 of 7.",
    "The patients completed day 7 of the 14-day follow-up on Tuesday.",
    "Findings were discussed in part 1 of 3, on pages 2 to 4.",
    "Figure 2. We observed 4 out of 35 events at site 1 and 6 out of 47 at site 2.",
)


def ratios(check=False):
    for i, text in enumerate(counts, 1):
        if (i > 32) != check:
            continue
        caption = text.startswith(("Figure", "Table"))
        yield dict(id=f"PMC00000-fraction-{i:02}", group="reports", index=i, kind="synthetic",
                   role="figure" if caption else "numeric", selected="check" if check else "development",
                   reference="numeric", ordinal=0, page=1, line=0, source=text, heading=False,
                   figure=caption, near=[text], position=0, style=2, excerpt=False)



# Original short expressions, not extracted from any paper. Some change
# order in natural prose, but each reference must stay with its clause.
notation = (
    "Here ⟦Eq1⟧ and ⟦Eq2⟧ are unknown constants.",
    "Only ⟦Eq7⟧ is zero; ⟦Eq8⟧ is not.",
    "The residual is ⟦Eq31⟧, where ⟦Eq32⟧ denotes the intercept.",
    "Let ⟦Eq3⟧ represent the number of observations and ⟦Eq4⟧ their mean.",
    "If ⟦Eq5⟧ holds, so does ⟦Eq6⟧.",
    "For ⟦Eq45⟧, the minimum occurs at ⟦Eq46⟧.",
    "Substituting ⟦Eq91⟧ into ⟦Eq92⟧ gives ⟦Eq93⟧.",
    "There are 12 entries in ⟦Eq15⟧ and 15 in ⟦Eq16⟧.",
    "We evaluated ⟦Eq64⟧ and computed its 95% confidence interval.",
    "The dashed line is labelled ⟦Eq120⟧ in Figure 8.",
    "The difference ⟦Eq9⟧ was not statistically significant (P = 0.18).",
    "The observed value is ⟦Eq11⟧. Its square is ⟦Eq12⟧.",
    "The cost function ⟦Eq17⟧ is strictly convex.",
    "Use the two conditions, ⟦Eq2⟧ and ⟦Eq3⟧, independently.",
    "The first estimate, ⟦Eq40⟧, was less precise than the second, ⟦Eq41⟧.",
    "The sum of ⟦Eq8⟧, ⟦Eq9⟧ and ⟦Eq10⟧ is constant.",
    "⟦Eq4⟧ is defined for all positive integers.",
    "For comparison, replace ⟦Eq8⟧ with ⟦Eq9⟧.",
    "The analysis excluded points outside ⟦Eq111⟧.",
    "The constant in ⟦Eq71⟧ need not equal the one in ⟦Eq72⟧.",
)


def formulae():
    for i, text in enumerate(notation, 1):
        yield dict(id=f"PMC00000-equation-{i:02}", group="equation", index=i, kind="synthetic",
                   role="body", selected="equation", reference="body", ordinal=0, page=1, line=0,
                   source=text, heading=False, figure=False, near=[text], position=0, style=2, excerpt=False)


if __name__ == "__main__":
    import argparse
    import ReadingCases as corpus

    groups = {"formulae": formulae, "counts": ratios, "counts-check": lambda: ratios(True),
              "dialogue": dialogue, "notation": controls, "validation": holdout, "roles": senses,
              "roles-check": lambda: senses(True)}
    cli = argparse.ArgumentParser(description=__doc__)
    cli.add_argument("group", choices=groups)
    cli.add_argument("name", help="Name of a new local trial directory")
    opts = cli.parse_args()
    if not opts.name.isascii() or not opts.name.replace("-", "").isalnum():
        cli.error("Use only letters, digits and hyphens")
    corpus.save(corpus.base / opts.name, groups[opts.group]())


# Predeclared contrast sentences. Outcomes are compared against the
# original strings on both local engines, not added to the 220 papers.
contrast_phrases = [
    ("behaviour", "The prevalence of weekly tea consumption among residents was 32%."),
    ("behaviour", "We assessed the prevalence of daily soft drink intake across age groups."),
    ("behaviour", "Among commuters, the prevalence of helmet use increased after the campaign."),
    ("behaviour", "Prevalence and correlates of sedentary behaviour in the general population"),
    ("behaviour", "Vaping prevalence among young adults declined from 9% to 6%."),
    ("behaviour", "The prevalence of women who reported skipping breakfast rose slightly."),
    ("behaviour", "We did not estimate the prevalence of recent alcohol use among students."),
    ("behaviour", "The surveys examined the prevalence of smoking in rural communities."),
    ("indicator", "The prevalence of low birth weight was similar across the regions."),
    ("indicator", "The prevalence of LBW among newborns remained close to 6%."),
    ("indicator", "The table compares feature prevalence across two large datasets."),
    ("indicator", "Reported prevalence of workplace harassment among employees"),
    ("indicator", "We estimated IPV prevalence in a survey on domestic violence."),
    ("indicator", "The prevalence of physical violence in the previous year was uncertain."),
    ("disease", "We compared the prevalence of asthma in smokers and nonsmokers."),
    ("disease", "Alcohol use disorder prevalence was higher in the second survey."),
    ("disease", "The prevalence of cigarette smoking-related disease is unknown."),
    ("disease", "Higher prevalence of diabetes was not explained by sugar intake."),
    ("disease", "We examined the prevalence of alcohol use disorder in adults."),
    ("disease", "The prevalence of anxiety among people experiencing violence increased."),
    ("controls", "The prevalence of smoking cessation attempts was 45%."),
    ("controls", "We estimated both smoking prevalence and the prevalence of hypertension."),
    ("controls", "The IPV vaccination program did not measure disease prevalence."),
    ("controls", "The authors did not estimate a prevalence ratio in that study."),
    ("staging", "Tumor node metastasis classification: implications for clinical reporting"),
    ("staging", "The report identified two regional lymph nodes but no distant metastases."),
    ("staging", "The primary tumour was small, and the sentinel lymph node was negative."),
    ("platelets", "The review distinguished thromboinflammation from thrombosis."),
    ("platelets", "Platelet activation did not imply increased platelet aggregation."),
    ("oils", "The authors compared neem oil with andiroba seed oil."),
    ("oils", "A biodegradable material made with andiroba oil and cassava starch"),
    ("statistics", "The rate fell from 29·5% to 17·3% (P-value = 0·008)."),
    ("statistics", "The coefficient was negative (β = −0·027, 95% CI: −0·052, −0·002)."),
    ("statistics", "The 5- to 12-mm gap was visible in the second panel."),
    ("statistics", "The products 3·4 and 2·10³ are not decimal fractions."),
    ("reverse", "血小板计数下降与血小板活化并不等同。"),
    ("reverse", "研究中未发现区域淋巴结转移。"),
    ("reverse", "在校学生的身体活动不足与学习时间有关。")
]


def contrasts():
    for i, (domain, text) in enumerate(contrast_phrases, 1):
        title = text.endswith(("population", "reporting", "starch", "employees"))
        role = "title" if title else "numeric" if any(c.isdigit() for c in text) else "body"
        yield dict(id=f"PMC00000-term-{i:02}", group="contrasts", index=i, kind="synthetic",
                   role=role, selected=domain, reference=role, ordinal=0, page=1, line=0,
                   source=text, heading=title, figure=False, near=[text], position=0,
                   style=2, excerpt=False)


# A second set kept separate from the prevalence controls. Check the
# meaning of a qualifier, including sentences that explicitly negate it.
def qualifiers():
    samples = [
        ("work", "We examined the prevalence of workplace harassment in the previous year."),
        ("work", "Reports of online harassment fell after the rule was introduced."),
        ("work", "Few participants reported harassment by customers."),
        ("work", "Staff surveys addressed verbal harassment in public places."),
        ("work", "Workplace harassment among public transport workers"),
        ("work", "The study did not ask whether a patient had experienced harassment."),
        ("work", "Two outlets reported harassment during the election."),
        ("work", "Reported prevalence of harassment among older adults"),
        ("sex", "The report describes both sexual harassment and bullying."),
        ("sex", "Researchers asked respondents about sexual harassment at work."),
        ("sex", "These observations did not establish that sexual harassment occurred."),
        ("sex", "We estimated the prevalence of sexual harassment across three sectors."),
        ("indicator", "The prevalence of low birth weight among infants was lower in the second year."),
        ("indicator", "In this neonatal sample, the prevalence of LBW fell from 7% to 6%."),
        ("indicator", "Prevalence of school bullying among adolescent respondents"),
        ("indicator", "We compared the prevalence of seat belt use across districts."),
        ("disease", "We estimated the prevalence of anxiety in staff who reported online harassment."),
        ("disease", "The prevalence of lung disease among commuters who smoked was unknown."),
        ("disease", "The prevalence of depression after workplace bullying was uncertain."),
        ("disease", "The study assessed the prevalence of diabetes in a neonatal care workforce."),
        ("controls", "The umpire reviewed an appeal for LBW in the second innings of the cricket match."),
        ("controls", "The authors discussed the prevalence of false alarms in the signal data."),
        ("controls", "The prevalence of violence-related injuries declined slightly."),
        ("controls", "The rate was 8·1% (95% CI: 7·8, 8·5), not 8·1 times the reference rate."),
    ]
    for i, (domain, text) in enumerate(samples, 1):
        title = not text.endswith(".")
        role = "title" if title else "numeric" if any(c.isdigit() for c in text) else "body"
        yield dict(id=f"PMC00000-check-{i:02}", group="qualifiers", index=i, kind="synthetic",
                   role=role, selected=domain, reference=role, ordinal=0, page=1, line=0,
                   source=text, heading=title, figure=False, near=[text], position=0,
                   style=2, excerpt=False)

def stage_controls():
    samples = [
        ("staging", "Agreement on tumour node metastasis (TNM)7 between centres"),
        ("staging", "We analysed tumor node metastasis (TNM)9 in two registries."),
        ("staging", "Tumor-node-metastasis (TNM) classification in a national registry"),
        ("staging", "The authors reported tumour, node, metastasis (TNM) categories."),
        ("staging", "The study used tumour node metastasis (TNM) criteria."),
        ("staging", "A comparison of tumor node metastasis (TNM)7 and TNM8 in lung cancer"),
        ("staging", "They assessed the reliability of tumour node metastasis (TNM)⁵."),
        ("staging", "This study compared tumor node metastasis (TNM) staging and clinical assessment."),
        ("staging", "The same tumor node metastasis (TNM) system was used in 2017 and 2021."),
        ("staging", "We assessed tumor deposits and lymph node involvement in rectal cancer."),
        ("staging", "Tumour deposits in colon cancer were evaluated by two pathologists."),
        ("staging", "The authors used the term tumour deposit in a review of colorectal tumours."),
        ("staging", "This study used tumor node metastasis (TNM) classification for colorectal cancer."),
        ("controls", "The authors did not report the presence of tumour deposits outside the liver."),
        ("controls", "The paragraph about a deposit at the bank was unrelated to clinical staging."),
        ("controls", "The source described the new tumor board and the TNM report separately."),
    ]
    for i, (domain, text) in enumerate(samples, 1):
        title = not text.endswith(".")
        role = "title" if title else "numeric" if any(c.isdigit() for c in text) else "body"
        yield dict(id=f"PMC00000-stage-{i:02}", group="staging", index=i, kind="synthetic",
                   role=role, selected=domain, reference=role, ordinal=0, page=1, line=0,
                   source=text, heading=title, figure=False, near=[text], position=0,
                   style=2, excerpt=False)
